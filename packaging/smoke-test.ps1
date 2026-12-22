<#
.SYNOPSIS
Tries out a finished package the way a stranger's PC would: unpacked into a folder with a space and
foreign letters in its name, with neither .NET nor ffmpeg within reach.
#>
param(
    [Parameter(Mandatory = $true)][string]$Zip,
    # The version the program has to give for itself.
    [string]$Version,
    # A folder with Mesa's files, to open the window on a machine without a graphics driver.
    [string]$Mesa
)

. "$PSScriptRoot\common.ps1"
trap { Stop-Script $_ }

function Assert($Condition, [string]$Message) { if (-not $Condition) { throw $Message } }

$Zip = (Resolve-Path $Zip).Path
$done = New-Object System.Collections.Generic.List[string]

# e with an acute accent is in the code page of western Windows, the Japanese letters are not.
$place = Join-Path ([IO.Path]::GetTempPath()) ("Retime Tool caf" + [char]0xE9 + ' ' + [char]0x8D70 + [char]0x8005 + ' ' + [guid]::NewGuid().ToString('N').Substring(0, 6))
New-Item -ItemType Directory $place | Out-Null
try {
    # --- what is in it
    $sum = "$Zip.sha256"
    Assert (Test-Path -LiteralPath $sum) "There is no $sum"
    Assert ((Get-Content -LiteralPath $sum -Raw) -eq "$(Get-Sha256 $Zip)  $(Split-Path $Zip -Leaf)`n") "$sum does not fit the zip"

    Expand-Archive -LiteralPath $Zip -DestinationPath $place
    $top = @(Get-ChildItem -LiteralPath $place)
    Assert ($top.Count -eq 1 -and $top[0].PSIsContainer) "The zip has to hold one folder, not $(($top | ForEach-Object { $_.Name }) -join ', ')"
    $folder = $top[0].FullName
    foreach ($file in 'RetimeTool.exe', 'ffmpeg.exe', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.md', 'licenses\ffmpeg-README.txt') {
        Assert (Test-Path -LiteralPath (Join-Path $folder $file)) "The package has no $file"
    }

    $extra = @(Get-ChildItem -LiteralPath $folder -Recurse -File | Where-Object { $_.Extension -in '.pdb', '.xml', '.json' })
    Assert ($extra.Count -eq 0) "The package has files nobody needs: $(($extra | ForEach-Object { $_.Name }) -join ', ')"

    $app = Join-Path $folder 'RetimeTool.exe'
    $ffmpeg = Join-Path $folder 'ffmpeg.exe'
    if ($Version) {
        $file = (Get-Item -LiteralPath $app).VersionInfo
        Assert ($file.ProductVersion.Split('+')[0] -eq $Version) "RetimeTool.exe says it is version $($file.ProductVersion), not $Version"
        Assert ($file.FileVersion -eq "$($Version.Split('-')[0]).0") "RetimeTool.exe has the file version $($file.FileVersion)"
    }

    Add-Type -AssemblyName System.Drawing
    Add-Type -Namespace RetimeTool -Name Icons -MemberDefinition '[DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int ExtractIconExW(string file, int index, IntPtr large, IntPtr small, int count);'
    Assert ([RetimeTool.Icons]::ExtractIconExW($app, -1, [IntPtr]::Zero, [IntPtr]::Zero, 0) -ge 1) 'RetimeTool.exe has no icon'

    # --- alone with Windows
    $bare = @{ PATH = "$env:SystemRoot\System32;$env:SystemRoot"; DOTNET_ROOT = $null; DOTNET_ROOT_X64 = $null; 'DOTNET_ROOT(x86)' = $null; RETIMETOOL_DATA_DIR = $null }
    foreach ($program in 'ffmpeg.exe', 'dotnet.exe') {
        Assert (-not (Test-Path "$env:SystemRoot\System32\$program") -and -not (Test-Path "$env:SystemRoot\$program")) "Windows' own folder has a $program, which makes this test worthless"
    }

    $help = Invoke-Program $app @('--help') $bare
    Assert ($help.Code -eq 0 -and $help.Output -match '--export') "--help failed (code $($help.Code))`n$($help.All)"
    if ($Version -and $Version -ne '0.0.0') { Assert ($help.Output.StartsWith("Retime Tool ${Version}:")) "--help does not begin with the version: $($help.Output.Split("`n")[0])" }
    $done.Add('--help')

    # --- a video in, a video out
    $source = Join-Path $place 'run 1.mp4'
    $target = Join-Path $place 'comparison.mp4'
    $made = Invoke-Program $ffmpeg @('-v', 'error', '-f', 'lavfi', '-i', 'testsrc2=s=320x180:r=60', '-f', 'lavfi', '-i', 'sine=r=48000',
        '-frames:v', '150', '-shortest', '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-c:a', 'aac', $source) $bare
    Assert ($made.Code -eq 0) "The packaged ffmpeg could not make a video`n$($made.All)"

    $export = Invoke-Program $app @('--data-dir', (Join-Path $place 'data'), '--open', $source, '--export', $target) $bare 300
    Assert ($export.Code -eq 0) "--export failed (code $($export.Code))`n$($export.All)"
    $summary = [regex]::Match($export.Output, 'rate=(\S+) frames=(\d+) encoder=(\S+)')
    Assert $summary.Success "--export gave no summary`n$($export.All)"

    $count = Invoke-Program $ffmpeg @('-v', 'error', '-i', $target, '-map', '0:v', '-f', 'null', '-progress', 'pipe:1', '-') $bare
    $frames = [regex]::Matches($count.Output, '(?m)^frame=(\d+)')
    Assert ($count.Code -eq 0 -and $frames.Count -gt 0) "The export cannot be read`n$($count.All)"

    # The video's 150, and the three seconds for which a comparison shows the final times.
    $counted = [int]$frames[$frames.Count - 1].Groups[1].Value
    Assert ($counted -eq 330 -and [int]$summary.Groups[2].Value -eq 330) "The export has to have 330 frames, the app wrote $($summary.Groups[2].Value) and ffmpeg counts $counted"
    $sound = Invoke-Program $ffmpeg @('-v', 'error', '-i', $target, '-map', '0:a', '-f', 'null', '-') $bare
    Assert ($sound.Code -eq 0) "The export has no sound`n$($sound.All)"
    $done.Add("--export wrote the $counted frames it should at $($summary.Groups[1].Value) fps with $($summary.Groups[3].Value)")

    # --- the window
    if ($Mesa) {
        Install-Mesa $Mesa $folder
        $bare['GALLIUM_DRIVER'] = 'llvmpipe'
    }

    Expand-Screen
    $reason = Test-Window $app $place $bare
    if (-not $reason) { $done.Add('the window opens') }
    elseif ($OnGitHub) { Write-Caution 'Package window not tried' $reason }
    else { throw $reason }

    Write-Fact 'Package smoke test' "passed: $($done -join '; ')"
}
finally { Remove-Item -LiteralPath $place -Recurse -Force -ErrorAction SilentlyContinue }
exit 0
