<#
.SYNOPSIS
Downloads one of the pinned tools, checks it, and puts the files that are needed into a folder.

.DESCRIPTION
ffmpeg   ffmpeg.exe goes into the package; the tests use it too.
mesa     OpenGL drawn by the processor, for the window tests on GitHub's machines, which have no
         graphics driver. It is not in the package.
#>
param(
    [Parameter(Mandatory = $true)][ValidateSet('ffmpeg', 'mesa')][string]$Name,
    [Parameter(Mandatory = $true)][string]$Destination,
    # Only to try this script out without the network, with a file:/// address.
    [string]$Url,
    [string]$Sha256
)

. "$PSScriptRoot\common.ps1"
trap { Stop-Script $_ }

$pins = @{
    # The checksum is the publisher's own, from
    # https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-7.1-essentials_build.zip.sha256
    # That page went when 7.1 stopped being the current release; it is kept at
    # https://web.archive.org/web/20250103143638id_/https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-7.1-essentials_build.zip.sha256
    # WinGet's manifest for Gyan.FFmpeg.Essentials 7.1 names the same address and the same checksum.
    ffmpeg = @{
        Url = 'https://github.com/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip'
        Sha256 = 'fa7d4d7e795db0e2503f49f105f46ed5852386f0cfdd819899be3b65ebde24fc'
        Files = @('bin\ffmpeg.exe', 'bin\ffprobe.exe', 'LICENSE', 'README.txt')
    }
    # The checksum is the digest GitHub publishes for the file.
    mesa = @{
        Url = 'https://github.com/pal1000/mesa-dist-win/releases/download/26.2.8/mesa3d-26.2.8-release-msvc.7z'
        Sha256 = 'e4d6da116961fc5ab94c0b94ec3717a2f1c6fb93571d39f7544a20bb56c13c53'
        Files = @('x64\opengl32.dll', 'x64\libgallium_wgl.dll')
    }
}

$pin = $pins[$Name]
if (-not $Url) { $Url = $pin.Url }
if (-not $Sha256) { $Sha256 = $pin.Sha256 }

$work = Join-Path ([IO.Path]::GetTempPath()) "retimetool-fetch-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
New-Item -ItemType Directory $work | Out-Null
try {
    $archive = Join-Path $work ([IO.Path]::GetFileName(([uri]$Url).LocalPath))
    & curl.exe --fail --location --silent --show-error --retry 5 --retry-delay 3 --output $archive $Url
    if ($LASTEXITCODE -ne 0) { throw "$Url could not be downloaded (curl code $LASTEXITCODE)" }

    $actual = Get-Sha256 $archive
    if ($actual -ne $Sha256) { throw "$Url does not have the pinned checksum. Expected $Sha256, got $actual" }

    # Only after the check is anything in it opened.
    $unpacked = Join-Path $work 'unpacked'
    New-Item -ItemType Directory $unpacked | Out-Null
    if ($archive.EndsWith('.zip')) { Expand-Archive -LiteralPath $archive -DestinationPath $unpacked }
    else {
        & 7z x -y "-o$unpacked" $archive | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "7z could not unpack $archive (code $LASTEXITCODE)" }
    }

    New-Item -ItemType Directory $Destination -Force | Out-Null
    foreach ($file in $pin.Files) {
        # Some archives have one folder around everything.
        $found = @(Get-ChildItem $unpacked -Recurse -File | Where-Object { $_.FullName.EndsWith("\$file") } | Sort-Object { $_.FullName.Length })
        if ($found.Count -eq 0) { throw "There is no $file in $Url" }
        Copy-Item -LiteralPath $found[0].FullName $Destination -Force
    }

    Write-Host "$Name is in ${Destination}: $($pin.Files -join ', ')"
}
finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
exit 0
