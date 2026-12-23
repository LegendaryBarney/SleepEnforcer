$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$cscPath = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $cscPath)) {
    throw "Cannot find .NET Framework C# compiler at: $cscPath"
}

$testExe = Join-Path $projectRoot "tests\SleepEnforcerTests.exe"
$updateTestExe = Join-Path $projectRoot "tests\UpdateTests.exe"
$syncTestExe = Join-Path $projectRoot "tests\SyncAndQrTests.exe"
$uiTestExe = Join-Path $projectRoot "tests\UiOffscreenRenderTests.exe"
$bug39TestExe = Join-Path $projectRoot "tests\FullscreenAndGuardTests.exe"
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
    (Join-Path $projectRoot "src\ActiveInputDetector.cs")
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

$syncSources = @(
    (Join-Path $projectRoot "src\ReminderMode.cs")
    (Join-Path $projectRoot "src\UpdateModels.cs")
    (Join-Path $projectRoot "src\UpdatePolicy.cs")
    (Join-Path $projectRoot "src\SchedulePolicy.cs")
    (Join-Path $projectRoot "src\WorkSchedulePolicy.cs")
    (Join-Path $projectRoot "src\AppSettings.cs")
    (Join-Path $projectRoot "src\SedentaryBreakStateMachine.cs")
    (Join-Path $projectRoot "src\SyncModels.cs")
    (Join-Path $projectRoot "src\SyncCrypto.cs")
    (Join-Path $projectRoot "src\SyncProtocol.cs")
    (Join-Path $projectRoot "src\SyncConflictResolver.cs")
    (Join-Path $projectRoot "src\SyncTransport.cs")
    (Join-Path $projectRoot "src\SyncCoordinator.cs")
    (Join-Path $projectRoot "src\QrCodeEncoder.cs")
    (Join-Path $projectRoot "tests\SyncAndQrTests.cs")
)

$uiSources = @(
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
    (Join-Path $projectRoot "src\QrCodeEncoder.cs")
    (Join-Path $projectRoot "src\ThemeTokens.cs")
    (Join-Path $projectRoot "src\FloatingCareBannerForm.cs")
    (Join-Path $projectRoot "src\LockOverlayForm.cs")
    (Join-Path $projectRoot "src\SedentaryBreakOverlayForm.cs")
    (Join-Path $projectRoot "src\SettingsForm.cs")
    (Join-Path $projectRoot "tests\UiOffscreenRenderTests.cs")
)

$bug39Sources = @(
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
    (Join-Path $projectRoot "src\QrCodeEncoder.cs")
    (Join-Path $projectRoot "src\ThemeTokens.cs")
    (Join-Path $projectRoot "src\FloatingCareBannerForm.cs")
    (Join-Path $projectRoot "src\SedentaryBreakOverlayForm.cs")
    (Join-Path $projectRoot "src\SettingsForm.cs")
    (Join-Path $projectRoot "tests\FullscreenAndGuardTests.cs")
)

$commonArgs = @(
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
)

$argsList = $commonArgs + @("/out:$testExe") + $sources
$updateArgsList = $commonArgs + @("/out:$updateTestExe") + $updateSources
$syncArgsList = $commonArgs + @("/out:$syncTestExe") + $syncSources
$uiArgsList = $commonArgs + @("/out:$uiTestExe") + $uiSources
$bug39ArgsList = $commonArgs + @("/out:$bug39TestExe") + $bug39Sources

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

Write-Host "Compiling sync and QR unit tests..."
& $cscPath @syncArgsList
if ($LASTEXITCODE -ne 0) {
    throw "Sync and QR test compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Compiling UI offscreen render tests..."
& $cscPath @uiArgsList
if ($LASTEXITCODE -ne 0) {
    throw "UI offscreen render test compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Compiling fullscreen and guard tests..."
& $cscPath @bug39ArgsList
if ($LASTEXITCODE -ne 0) {
    throw "Fullscreen and guard test compilation failed with exit code $LASTEXITCODE"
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

    Write-Host ""
    Write-Host "Running sync and QR unit tests..."
    & $syncTestExe
    if ($LASTEXITCODE -ne 0) {
        throw "Sync and QR unit tests failed with exit code $LASTEXITCODE"
    }

    Write-Host ""
    Write-Host "Running UI offscreen render tests..."
    & $uiTestExe
    if ($LASTEXITCODE -ne 0) {
        throw "UI offscreen render tests failed with exit code $LASTEXITCODE"
    }

    Write-Host ""
    Write-Host "Running fullscreen and guard tests..."
    & $bug39TestExe
    if ($LASTEXITCODE -ne 0) {
        throw "Fullscreen and guard tests failed with exit code $LASTEXITCODE"
    }
}
finally {
    if (Test-Path $testExe) {
        Remove-Item $testExe -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $updateTestExe) {
        Remove-Item $updateTestExe -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $syncTestExe) {
        Remove-Item $syncTestExe -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $uiTestExe) {
        Remove-Item $uiTestExe -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $bug39TestExe) {
        Remove-Item $bug39TestExe -Force -ErrorAction SilentlyContinue
    }
}
