$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$cscPath = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $cscPath)) {
    throw "Cannot find .NET Framework C# compiler at: $cscPath"
}

$e2eDir = Join-Path $env:TEMP "SleepEnforcer-e2e"
if (-not (Test-Path $e2eDir)) {
    New-Item -ItemType Directory -Path $e2eDir -Force | Out-Null
}
$hostExe = Join-Path $e2eDir "SyncE2eHost.exe"

$sources = @(
    (Join-Path $projectRoot "src\AssemblyInfo.cs")
    (Join-Path $projectRoot "src\ReminderMode.cs")
    (Join-Path $projectRoot "src\UpdateModels.cs")
    (Join-Path $projectRoot "src\UpdatePolicy.cs")
    (Join-Path $projectRoot "src\SchedulePolicy.cs")
    (Join-Path $projectRoot "src\WorkSchedulePolicy.cs")
    (Join-Path $projectRoot "src\AppSettings.cs")
    (Join-Path $projectRoot "src\SleepMelodySynthesizer.cs")
    (Join-Path $projectRoot "src\WindowsSleepMelodyPlayer.cs")
    (Join-Path $projectRoot "src\SedentaryBreakStateMachine.cs")
    (Join-Path $projectRoot "src\HoldToUnlockTracker.cs")
    (Join-Path $projectRoot "src\DisplayLayoutHelper.cs")
    (Join-Path $projectRoot "src\NativeMethods.cs")
    (Join-Path $projectRoot "src\ActiveInputDetector.cs")
    (Join-Path $projectRoot "src\SyncModels.cs")
    (Join-Path $projectRoot "src\SyncCrypto.cs")
    (Join-Path $projectRoot "src\SyncProtocol.cs")
    (Join-Path $projectRoot "src\SyncConflictResolver.cs")
    (Join-Path $projectRoot "src\SyncTransport.cs")
    (Join-Path $projectRoot "src\SyncCoordinator.cs")
    (Join-Path $projectRoot "src\QrCodeEncoder.cs")
    (Join-Path $projectRoot "src\ThemeTokens.cs")
    (Join-Path $projectRoot "src\FloatingCareBannerForm.cs")
    (Join-Path $projectRoot "src\LockOverlayForm.cs")
    (Join-Path $projectRoot "src\SedentaryBreakOverlayForm.cs")
    (Join-Path $projectRoot "src\SettingsForm.cs")
    (Join-Path $projectRoot "tests\SyncE2eHost.cs")
)

$argsList = @(
    "/nologo"
    "/utf8output"
    "/target:exe"
    "/warn:4"
    "/warnaserror+"
    "/reference:System.dll"
    "/reference:System.Core.dll"
    "/reference:System.Drawing.dll"
    "/reference:System.Security.dll"
    "/reference:System.Windows.Forms.dll"
    "/reference:System.Runtime.Serialization.dll"
    "/out:$hostExe"
) + $sources

try {
    Write-Host "=== Compiling real Windows SyncE2eHost.exe (zero foreground windows, zero Mutex) ==="
    & $cscPath @argsList
    if ($LASTEXITCODE -ne 0) {
        throw "SyncE2eHost.cs compilation failed with exit code $LASTEXITCODE"
    }
    Write-Host "Built: $hostExe"

    Write-Host "=== Running real cross-process C# <-> Kotlin Socket E2E test suite ==="
    $env:JAVA_HOME = "C:\Users\user\AppData\Local\Programs\jdk-21"
    $env:ANDROID_HOME = "C:\Users\user\AppData\Local\Android\Sdk"
    $env:SYNC_E2E_HOST_EXE = $hostExe
    Push-Location (Join-Path $projectRoot "android")
    try {
        & .\gradlew.bat :app:testDebugUnitTest --tests "com.sleepenforcer.android.sync.CrossProcessSyncE2eTest" --rerun --no-daemon
        if ($LASTEXITCODE -ne 0) {
            throw "CrossProcessSyncE2eTest failed with exit code $LASTEXITCODE"
        }
    }
    finally {
        Pop-Location
        Remove-Item Env:SYNC_E2E_HOST_EXE -ErrorAction SilentlyContinue
    }

    $xmlPath = Join-Path $projectRoot "android\app\build\test-results\testDebugUnitTest\TEST-com.sleepenforcer.android.sync.CrossProcessSyncE2eTest.xml"
    if (-not (Test-Path $xmlPath)) {
        throw "Expected JUnit XML report not found: $xmlPath"
    }
    [xml]$report = Get-Content $xmlPath -Encoding UTF8
    $suite = $report.testsuite
    $tests = [int]$suite.tests
    $skipped = [int]$suite.skipped
    $failures = [int]$suite.failures
    $errors = [int]$suite.errors
    Write-Host "=== E2E REPORT: tests=$tests, skipped=$skipped, failures=$failures, errors=$errors ==="
    if ($tests -le 0 -or $skipped -gt 0 -or $failures -gt 0 -or $errors -gt 0) {
        throw "Cross-process E2E gate FAILED: tests=$tests skipped=$skipped failures=$failures errors=$errors"
    }
    Write-Host "CROSS-PROCESS C# <-> KOTLIN SOCKET E2E GATE: PASS!"
}
finally {
    if (Test-Path $e2eDir) {
        Remove-Item $e2eDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
