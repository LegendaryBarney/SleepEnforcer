param(
    [string]$OutPath = ""
)

$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$cscPath = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $cscPath)) {
    throw "Cannot find .NET Framework C# compiler at: $cscPath"
}

if ([string]::IsNullOrWhiteSpace($OutPath)) {
    $distDir = Join-Path $projectRoot "dist"
    if (-not (Test-Path $distDir)) {
        New-Item -ItemType Directory -Path $distDir -Force | Out-Null
    }
    $outputExe = Join-Path $distDir "SleepEnforcer.exe"
}
else {
    $outputExe = $OutPath
    $outDir = Split-Path -Parent $outputExe
    if (-not [string]::IsNullOrWhiteSpace($outDir) -and -not (Test-Path $outDir)) {
        New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    }
}
$srcDir = Join-Path $projectRoot "src"
$sourceFiles = Get-ChildItem -Path $srcDir -Filter "*.cs" | Sort-Object Name | ForEach-Object { $_.FullName }

$argsList = @(
    "/nologo"
    "/utf8output"
    "/target:winexe"
    "/platform:anycpu"
    "/optimize+"
    "/warn:4"
    "/warnaserror+"
    "/reference:System.dll"
    "/reference:System.Core.dll"
    "/reference:System.Drawing.dll"
    "/reference:System.Security.dll"
    "/reference:System.Windows.Forms.dll"
    "/reference:System.Runtime.Serialization.dll"
    "/out:$outputExe"
) + $sourceFiles

Write-Host "Building SleepEnforcer.exe with $cscPath ..."
& $cscPath @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

$fileInfo = Get-Item $outputExe
Write-Host ("Build succeeded: {0} ({1:N0} bytes)" -f $fileInfo.FullName, $fileInfo.Length)
