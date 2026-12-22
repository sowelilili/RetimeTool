<#
.SYNOPSIS
Makes RetimeTool-<version>-win-x64.zip and its checksum: one folder that runs on a PC without .NET
and without ffmpeg.

.EXAMPLE
packaging\package.ps1 -Version 1.0.0

.EXAMPLE
packaging\package.ps1 -Ffmpeg C:\tools\ffmpeg\bin\ffmpeg.exe
Uses an ffmpeg.exe that is there already instead of downloading the pinned one. A release needs the pinned one.
#>
param(
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version = '0.0.0',
    # The program, with its README.txt beside it or one folder up.
    [string]$Ffmpeg,
    [string]$Output
)

. "$PSScriptRoot\common.ps1"
trap { Stop-Script $_ }

# The ffmpeg.exe inside the archive that fetch.ps1 pins.
$ffmpegSha256 = '2ce797a0f88d7f067180338fb227f7b1928ea727bd9a4d7a1d022f7c52af71a3'

if (-not $Output) { $Output = Join-Path $Repository 'dist' }
New-Item -ItemType Directory $Output -Force | Out-Null
$Output = (Resolve-Path $Output).Path
$name = "RetimeTool-$Version-win-x64"
$folder = Join-Path $Output $name
$zip = Join-Path $Output "$name.zip"
$work = Join-Path $Output 'build'
foreach ($old in $folder, $zip, "$zip.sha256", $work) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }

# --- the program. One exe with .NET inside it, compiled ahead for a quicker start, and the native
# libraries beside it. Not trimmed: the bindings to FFmpeg and OpenGL find their functions by name.
# The build has a folder of its own, so that the one of the source tree stays as it is.
Invoke-Tool 'dotnet' @('publish', (Join-Path $Repository 'src\RetimeTool.App'), '-c', 'Release', '-r', 'win-x64', '--self-contained',
    '--artifacts-path', $work, '-o', $folder, "-p:Version=$Version", '-p:PublishSingleFile=true', '-p:PublishReadyToRun=true', '-p:DebugType=none')

# Of FFmpeg the program calls these five libraries; the other three would only make the download larger.
foreach ($unused in 'avdevice-61.dll', 'avfilter-10.dll', 'postproc-58.dll') { Remove-Item (Join-Path $folder $unused) }

$programFiles = @(Get-ChildItem $folder -Recurse -File)
$odd = @($programFiles | Where-Object { $_.Extension -notin '.exe', '.dll' -or $_.DirectoryName -ne $folder })
if ($odd.Count -gt 0) { throw "The build left files that do not belong in the package: $(($odd | ForEach-Object { $_.Name }) -join ', ')" }

# --- ffmpeg
if (-not $Ffmpeg) {
    $tools = Join-Path $work 'ffmpeg'
    & "$PSScriptRoot\fetch.ps1" -Name ffmpeg -Destination $tools
    if ($LASTEXITCODE) { exit 1 }
    $Ffmpeg = Join-Path $tools 'ffmpeg.exe'
}

$Ffmpeg = (Resolve-Path $Ffmpeg).Path
if ((Get-Sha256 $Ffmpeg) -ne $ffmpegSha256) { Write-Caution 'ffmpeg' "$Ffmpeg is not the pinned build. THIRD-PARTY-NOTICES.md does not describe it, so do not publish this package" }
$encoders = (Invoke-Program $Ffmpeg @('-hide_banner', '-encoders')).Output
foreach ($encoder in 'libx264', 'h264_amf', 'h264_nvenc', 'h264_qsv', 'aac') {
    if ($encoders -notmatch "(?m)^ \S+ $encoder ") { throw "$Ffmpeg has no $encoder" }
}

Copy-Item $Ffmpeg (Join-Path $folder 'ffmpeg.exe')

# --- licences. The texts come out of the very packages that went into the program.
$assets = Get-Content -LiteralPath (Join-Path $work 'obj\RetimeTool.App\project.assets.json') -Raw | ConvertFrom-Json
$packages = @($assets.packageFolders.PSObject.Properties.Name)
$notices = Get-Content -LiteralPath (Join-Path $Repository 'THIRD-PARTY-NOTICES.md') -Raw -Encoding UTF8

function Get-Package([string]$Id, [string]$PackageVersion) {
    foreach ($root in $packages) {
        $path = Join-Path $root (Join-Path $Id.ToLowerInvariant() $PackageVersion)
        if (Test-Path $path) { return $path }
    }

    throw "The package $Id $PackageVersion is not in $($packages -join ', ')"
}

$used = @{}
foreach ($library in $assets.libraries.PSObject.Properties) {
    if ($library.Value.type -ne 'package') { continue }
    $id, $packageVersion = $library.Name.Split('/')

    # Only what puts a file into the package: other systems' libraries and mere collections do not.
    $target = @($assets.targets.PSObject.Properties | Where-Object { $_.Name -like '*win-x64' })[0].Value.($library.Name)
    $files = @('runtime', 'native' | ForEach-Object { if ($target.PSObject.Properties[$_]) { $target.$_.PSObject.Properties.Name } } | Where-Object { $_ -notlike '*/_._' })
    if ($files.Count -eq 0) { continue }
    $used[$id] = $packageVersion
    if ($notices -notmatch "\| $([regex]::Escape($id)) \| $([regex]::Escape($packageVersion)) \|") {
        throw "THIRD-PARTY-NOTICES.md does not name $id $packageVersion, which is in the package"
    }
}

$licences = Join-Path $folder 'licenses'
New-Item -ItemType Directory $licences | Out-Null
$runtime = @($assets.project.frameworks.PSObject.Properties)[0].Value.downloadDependencies | Where-Object name -eq 'Microsoft.NETCore.App.Runtime.win-x64'
$runtimeVersion = $runtime.version.Trim('[', ']').Split(',')[0]
$from = Get-Package $runtime.name $runtimeVersion
Copy-Item (Join-Path $from 'LICENSE.TXT') (Join-Path $licences 'dotnet-runtime-LICENSE.txt')
Copy-Item (Join-Path $from 'THIRD-PARTY-NOTICES.TXT') (Join-Path $licences 'dotnet-runtime-THIRD-PARTY-NOTICES.txt')
[IO.File]::WriteAllText((Join-Path $licences 'dotnet-runtime-VERSION.txt'), ".NET runtime $runtimeVersion`r`nhttps://github.com/dotnet/runtime/tree/v$runtimeVersion`r`n")
$from = Get-Package 'SkiaSharp' $used['SkiaSharp']
Copy-Item (Join-Path $from 'LICENSE.txt') (Join-Path $licences 'SkiaSharp-LICENSE.txt')
Copy-Item (Join-Path $from 'THIRD-PARTY-NOTICES.txt') (Join-Path $licences 'SkiaSharp-THIRD-PARTY-NOTICES.txt')
Copy-Item (Join-Path (Get-Package 'OpenTK.redist.glfw' $used['OpenTK.redist.glfw']) 'COPYING.md') (Join-Path $licences 'GLFW-COPYING.md')
Copy-Item (Join-Path (Get-Package 'FFmpeg.AutoGen' $used['FFmpeg.AutoGen']) 'LICENSE.txt') (Join-Path $licences 'FFmpeg.AutoGen-LICENSE.txt')

$near = Split-Path $Ffmpeg -Parent
$readme = @((Join-Path $near 'README.txt'), (Join-Path (Split-Path $near -Parent) 'README.txt') | Where-Object { Test-Path $_ })
if ($readme.Count -eq 0) { throw "There is no README.txt near $Ffmpeg; it lists the libraries in it" }
Copy-Item $readme[0] (Join-Path $licences 'ffmpeg-README.txt')
Copy-Item (Join-Path $Repository 'LICENSE') (Join-Path $folder 'LICENSE.txt')
Copy-Item (Join-Path $Repository 'THIRD-PARTY-NOTICES.md') $folder

# --- the zip. Written entry by entry, because Windows PowerShell's own way puts backslashes into the names.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$level = if ([Enum]::GetNames([IO.Compression.CompressionLevel]) -contains 'SmallestSize') { 'SmallestSize' } else { 'Optimal' }
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($file in Get-ChildItem $folder -Recurse -File | Sort-Object FullName) {
        $entry = $file.FullName.Substring($Output.Length + 1).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry, $level)
    }
}
finally { $archive.Dispose() }

$sha256 = Get-Sha256 $zip
[IO.File]::WriteAllText("$zip.sha256", "$sha256  $name.zip`n")

$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $parts = $archive.Entries | Group-Object {
        switch -Wildcard ($_.FullName) {
            '*/ffmpeg.exe' { 'ffmpeg.exe'; break }
            '*/RetimeTool.exe' { 'the program with .NET'; break }
            '*/av*.dll' { 'the FFmpeg libraries'; break }
            '*/sw*.dll' { 'the FFmpeg libraries'; break }
            '*.dll' { 'other libraries'; break }
            default { 'licences' }
        }
    } | ForEach-Object { [pscustomobject]@{ Name = $_.Name; Packed = ($_.Group | Measure-Object CompressedLength -Sum).Sum; Full = ($_.Group | Measure-Object Length -Sum).Sum } } | Sort-Object Packed -Descending
}
finally { $archive.Dispose() }

$whole = ($parts | Measure-Object Full -Sum).Sum
$list = ($parts | ForEach-Object { "$($_.Name) $(Get-Megabytes $_.Packed) (unpacked $(Get-Megabytes $_.Full))" }) -join "`n"
Write-Fact 'Package' "$name.zip is $(Get-Megabytes (Get-Item $zip).Length), unpacked $(Get-Megabytes $whole), with .NET $runtimeVersion`nSHA256 $sha256`n$list"
Remove-Item $work -Recurse -Force
exit 0
