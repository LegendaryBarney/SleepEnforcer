$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$cscPath = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $cscPath)) {
    throw "Cannot find .NET Framework C# compiler at: $cscPath"
}

$testExe = Join-Path $projectRoot "tests\SleepEnforcerTests.exe"
$updateTestExe = Join-Path $projectRoot "tests\UpdateTests.exe"
$sources = @(
    (Join-Path $projectRoot "src\ReminderMode.cs")
    (Join-Path $projectRoot "src\UpdateModels.cs")
    (Join-Path $projectRoot "src\UpdatePolicy.cs")
    (Join-Path $projectRoot "src\AppSettings.cs")
    (Join-Path $projectRoot "src\SleepMelodySynthesizer.cs")
    (Join-Path $projectRoot "src\CoreAudioMuteBackend.cs")
    (Join-Path $projectRoot "src\WindowsMuteGuard.cs")
    (Join-Path $projectRoot "src\WindowsSleepMelodyPlayer.cs")
    (Join-Path $projectRoot "src\SchedulePolicy.cs")
    (Join-Path $projectRoot "src\WorkSchedulePolicy.cs")
    (Join-Path $projectRoot "src\SedentaryBreakStateMachine.cs")
    (Join-Path $projectRoot "src\HoldToUnlockTracker.cs")
    (Join-Path $projectRoot "src\KeyboardFilterPolicy.cs")
    (Join-Path $projectRoot "src\DisplayLayoutHelper.cs")
    (Join-Path $projectRoot "src\NativeMethods.cs")
    (Join-Path $projectRoot "src\TrayIconFactory.cs")
    (Join-Path $projectRoot "tests\SleepEnforcerTests.cs")
)

$updateSources = @(
    (Join-Path $projectRoot "src\ReminderMode.cs")
    (Join-Path $projectRoot "src\SchedulePolicy.cs")
    (Join-Path $projectRoot "src\WorkSchedulePolicy.cs")
    (Join-Path $projectRoot "src\UpdateModels.cs")
    (Join-Path $projectRoot "src\UpdatePolicy.cs")
    (Join-Path $projectRoot "src\UpdateHttpClient.cs")
    (Join-Path $projectRoot "src\UpdateApplier.cs")
    (Join-Path $projectRoot "src\UpdateCoordinator.cs")
    (Join-Path $projectRoot "src\AppSettings.cs")
    (Join-Path $projectRoot "tests\UpdateTests.cs")
)

$commonArgs = @(
    "/nologo"
    "/utf8output"
    "/target:exe"
    "/warn:4"
    "/warnaserror+"
    "/reference:System.dll"
    "/reference:System.Drawing.dll"
    "/reference:System.Windows.Forms.dll"
    "/reference:System.Runtime.Serialization.dll"
)

$argsList = $commonArgs + @("/out:$testExe") + $sources
$updateArgsList = $commonArgs + @("/out:$updateTestExe") + $updateSources

Write-Host "Compiling unit tests..."
& $cscPath @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Test compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Compiling update unit tests..."
& $cscPath @updateArgsList
if ($LASTEXITCODE -ne 0) {
    throw "Update test compilation failed with exit code $LASTEXITCODE"
}

try {
    Write-Host "Running unit tests..."
    & $testExe
    if ($LASTEXITCODE -ne 0) {
        throw "Unit tests failed with exit code $LASTEXITCODE"
    }

    Write-Host ""
    Write-Host "Running update unit tests..."
    & $updateTestExe
    if ($LASTEXITCODE -ne 0) {
        throw "Update unit tests failed with exit code $LASTEXITCODE"
    }
}
finally {
    if (Test-Path $testExe) {
        Remove-Item $testExe -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $updateTestExe) {
        Remove-Item $updateTestExe -Force -ErrorAction SilentlyContinue
    }
}
