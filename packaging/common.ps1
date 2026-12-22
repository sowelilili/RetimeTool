# Shared by the scripts in this folder. They run in Windows PowerShell 5.1 and in PowerShell 7,
# so they are written in ASCII: 5.1 reads a file without a byte order mark in the system's code page.

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Repository = Split-Path $PSScriptRoot -Parent
$OnGitHub = $env:GITHUB_ACTIONS -eq 'true'

# On GitHub these become annotations, which can be read without signing in; the logs cannot.
function Write-Annotation([string]$Kind, [string]$Title, [string]$Message, [string]$Colour) {
    if ($OnGitHub) {
        $data = $Message.Replace('%', '%25').Replace("`r", '').Replace("`n", '%0A')
        $name = $Title.Replace('%', '%25').Replace("`r", '').Replace("`n", ' ').Replace(':', '%3A').Replace(',', '%2C')
        Write-Host "::$Kind title=$name::$data"
    }
    else { Write-Host "${Title}: $Message" -ForegroundColor $Colour }
}

function Write-Fact([string]$Title, [string]$Message) { Write-Annotation 'notice' $Title $Message 'Green' }
function Write-Caution([string]$Title, [string]$Message) { Write-Annotation 'warning' $Title $Message 'Yellow' }
function Write-Problem([string]$Title, [string]$Message) { Write-Annotation 'error' $Title $Message 'Red' }

# The end of a script that failed: called from its trap.
function Stop-Script($Failure) {
    $place = $Failure.InvocationInfo
    $script = if ($place.ScriptName) { Split-Path $place.ScriptName -Leaf } else { 'script' }
    Write-Problem "$script line $($place.ScriptLineNumber)" $Failure.Exception.Message
    exit 1
}

# Runs a command-line tool with its output on screen. If it fails, its errors go into the message.
function Invoke-Tool([string]$Program, [string[]]$Arguments) {
    $lines = New-Object System.Collections.Generic.List[string]
    & $Program @Arguments | ForEach-Object { $lines.Add("$_"); Write-Host $_ }
    if ($LASTEXITCODE -eq 0) { return }
    $told = @($lines | Where-Object { $_ -match '\berror\b' } | ForEach-Object { $_.Trim() } | Select-Object -Unique -First 12)
    if ($told.Count -eq 0) { $told = @($lines | Select-Object -Last 15) }
    throw "$Program $($Arguments[0]) ended with code $LASTEXITCODE`n$($told -join "`n")"
}

# Runs a program and gives back what it said. It works for the app too, which is not a console
# program, so that PowerShell would not wait for it. A variable set to $null is removed.
function Invoke-Program([string]$Program, [string[]]$Arguments, [hashtable]$Variables = @{}, [int]$Seconds = 120) {
    $start = New-Object System.Diagnostics.ProcessStartInfo $Program
    $start.Arguments = ($Arguments | ForEach-Object { if ($_ -match '[\s"]' -or $_ -eq '') { '"' + $_.Replace('"', '\"') + '"' } else { $_ } }) -join ' '
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($name in $Variables.Keys) {
        if ($null -eq $Variables[$name]) { $start.EnvironmentVariables.Remove($name) }
        else { $start.EnvironmentVariables[$name] = $Variables[$name] }
    }

    $process = [System.Diagnostics.Process]::Start($start)
    $output = $process.StandardOutput.ReadToEndAsync()
    $errors = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit($Seconds * 1000)) {
        $process.Kill()
        throw "$(Split-Path $Program -Leaf) did not end within $Seconds seconds"
    }

    return [pscustomobject]@{ Code = $process.ExitCode; Output = $output.Result; Errors = $errors.Result; All = ($output.Result + $errors.Result).Trim() }
}

function Get-Sha256([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

function Get-Megabytes([long]$Bytes) { return ($Bytes / 1MB).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + ' MB' }

# The screen of GitHub's machines is 1024x768, and Windows makes no window larger than the screen.
function Expand-Screen {
    if (-not $OnGitHub) { return }
    try { Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null }
    catch { Write-Host "The screen's size could not be changed: $($_.Exception.Message)" }
}

# Opens the app's window for a moment and looks at what it drew. Returns nothing if that went well,
# or the reason why this machine cannot show the window: no OpenGL 3.3, or a screen that is too
# small. Any other failure is the app's own and is thrown.
function Test-Window([string]$Program, [string]$Folder, [hashtable]$Variables = @{}) {
    $picture = Join-Path $Folder 'window.png'
    $run = Invoke-Program $Program @('--data-dir', (Join-Path $Folder 'window-data'), '--exit-after', '1', '--size', '1280x806', '--screenshot', $picture) $Variables
    if ($run.Code -ne 0) {
        $graphics = [regex]::Match($run.All, 'GLFWException: ((WGL:|Requested OpenGL|Failed to find a suitable pixel format)[^\r\n(]*)')
        if ($graphics.Success) { return "no OpenGL 3.3 here ($($graphics.Groups[1].Value.Trim()))" }
        throw "The window did not open (code $($run.Code))`n$($run.All)"
    }

    if (-not (Test-Path -LiteralPath $picture)) { throw "The window drew nothing`n$($run.All)" }
    $bytes = [IO.File]::ReadAllBytes($picture)
    $width = $bytes[18] * 256 + $bytes[19]
    $height = $bytes[22] * 256 + $bytes[23]
    if ($width -ne 1280 -or $height -ne 806) { return "the screen is too small: a window of 1280x806 became ${width}x$height" }
}

# Mesa draws OpenGL with the processor. Its two files beside an exe serve that exe alone.
function Install-Mesa([string]$Mesa, [string]$ProgramFolder) {
    Copy-Item (Join-Path $Mesa 'opengl32.dll'), (Join-Path $Mesa 'libgallium_wgl.dll') $ProgramFolder -Force
}
