<#
.SYNOPSIS
Runs the tests of a Release build, as CI does.

.DESCRIPTION
On GitHub the window tests draw with Mesa. If the window still cannot be shown there, they are
skipped with a warning that says why. That needs both CI and RETIMETOOL_SKIP_WINDOW_TESTS in the
environment, so on a normal PC they always run, and fail if they cannot.
#>
param(
    # A folder with ffmpeg.exe. Without it the one on the PATH is used.
    [string]$Ffmpeg,
    # A folder with Mesa's opengl32.dll and libgallium_wgl.dll.
    [string]$Mesa,
    [string]$Results
)

. "$PSScriptRoot\common.ps1"
trap { Stop-Script $_ }

if (-not $Results) { $Results = Join-Path $Repository 'TestResults' }
if ($Ffmpeg) { $env:PATH = "$((Resolve-Path $Ffmpeg).Path);$env:PATH" }
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { throw 'The tests need ffmpeg.exe on the PATH' }

$app = Join-Path $Repository 'src\RetimeTool.App\bin\Release\net10.0\win-x64\RetimeTool.exe'
if (-not (Test-Path $app)) { throw 'Build first: dotnet build -c Release' }

if ($Mesa) {
    Install-Mesa $Mesa (Split-Path $app -Parent)
    $env:GALLIUM_DRIVER = 'llvmpipe'
}

$env:RETIMETOOL_SKIP_WINDOW_TESTS = $null
if ($OnGitHub) {
    # The runner's screen is 1024x768, and Windows makes no window larger than the screen.
    try { Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null }
    catch { Write-Host "The screen's size could not be changed: $($_.Exception.Message)" }

    $folder = Join-Path ([IO.Path]::GetTempPath()) 'retimetool-window'
    New-Item -ItemType Directory $folder -Force | Out-Null
    $reason = Test-Window $app $folder
    if ($reason) {
        $env:RETIMETOOL_SKIP_WINDOW_TESTS = $reason
        Write-Caution 'Window tests skipped' $reason
    }
    else { Write-Fact 'Window' 'opens on this machine, so the window tests run' }
}

if (Test-Path $Results) { Remove-Item $Results -Recurse -Force }
$arguments = @('test', (Join-Path $Repository 'tests\RetimeTool.Tests'), '-c', 'Release', '--no-build', '--logger', 'trx;LogFileName=tests.trx',
    '--results-directory', $Results, '--blame-hang-timeout', '10m', '--blame-hang-dump-type', 'none')
$failure = $null
try { Invoke-Tool 'dotnet' $arguments } catch { $failure = $_.Exception.Message }

$file = Join-Path $Results 'tests.trx'
if (-not (Test-Path $file)) { throw "The tests did not run. $failure" }
$run = ([xml](Get-Content -LiteralPath $file -Raw -Encoding UTF8)).TestRun
$all = @($run.Results.UnitTestResult)
$passed = @($all | Where-Object outcome -eq 'Passed')
$failed = @($all | Where-Object outcome -eq 'Failed')
$skipped = @($all | Where-Object outcome -eq 'NotExecuted')

# GitHub keeps ten annotations of a kind from one step.
foreach ($test in $failed | Select-Object -First 8) {
    $text = ''
    $about = $test.SelectSingleNode("*[local-name()='Output']/*[local-name()='ErrorInfo']/*[local-name()='Message']")
    if ($about) { $text = $about.InnerText }
    if ($text.Length -gt 1500) { $text = $text.Substring(0, 1500) + ' ...' }
    Write-Problem $test.testName $text
}

$count = "$($passed.Count) passed, $($failed.Count) failed, $($skipped.Count) skipped of $($all.Count)"
if ($failed.Count -gt 0) { throw "$count`n$(($failed | Select-Object -First 30 | ForEach-Object { $_.testName }) -join "`n")" }
if ($failure) { throw "$count, but $failure" }
if ($passed.Count -eq 0) { throw 'No test ran' }
Write-Fact 'Tests' $count
exit 0
