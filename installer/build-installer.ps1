param(
    [string]$Version = "1.4.0",
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\GeminiTaskbar\GeminiTaskbar.csproj"
$stagingDir = Join-Path $PSScriptRoot "staging"
$distDir = Join-Path $PSScriptRoot "dist"
$issPath = Join-Path $PSScriptRoot "GeminiTaskbar.iss"

# Locate ISCC.exe
$isccCandidates = @(
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    throw "Inno Setup compiler (ISCC.exe) not found. Install it via: winget install --id JRSoftware.InnoSetup -e"
}

if (Test-Path $stagingDir) { Remove-Item $stagingDir -Recurse -Force }
New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

$outputExe = Join-Path $distDir "GeminiTaskbar-Setup-$Version.exe"
if (Test-Path $outputExe) { Remove-Item $outputExe -Force }

$solutionPath = Join-Path $repoRoot "GeminiTaskbar.sln"
Write-Host "Running tests..." -ForegroundColor Cyan
dotnet test $solutionPath -c Release
if ($LASTEXITCODE -ne 0) {
    throw "dotnet test failed with exit code $LASTEXITCODE"
}

$numericVersion = ($Version -split '-', 2)[0]
$selfContained = if ($FrameworkDependent) { "false" } else { "true" }
Write-Host "Publishing GeminiTaskbar ($Version, self-contained=$selfContained)..." -ForegroundColor Cyan

dotnet publish $projectPath `
    -c Release `
    -r win-x64 `
    --self-contained $selfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -p:FileVersion=$numericVersion `
    -p:AssemblyVersion=$numericVersion `
    -o $stagingDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Write-Host "Building Inno Setup installer..." -ForegroundColor Cyan
& $iscc "/DMyAppVersion=$Version" $issPath
if ($LASTEXITCODE -ne 0) {
    throw "ISCC.exe failed with exit code $LASTEXITCODE"
}

if (-not (Test-Path $outputExe)) {
    throw "Expected installer was not created at $outputExe"
}

$sizeMb = [math]::Round((Get-Item $outputExe).Length / 1MB, 2)
Write-Host "Installer built successfully: $outputExe ($sizeMb MB)" -ForegroundColor Green
