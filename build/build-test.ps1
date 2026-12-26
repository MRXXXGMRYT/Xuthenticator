<#
.SYNOPSIS
Builds the isolated Xuthenticator test flavor (XuthenticatorTest) so it can run alongside the real app.

.DESCRIPTION
Publishes the WPF app with TestBuild=true, which compiles XuthenticatorTest.exe with its own data folder
(%LOCALAPPDATA%\XuthenticatorTest), single-instance mutex/events and launch-at-sign-in registry value.
The real build (%LOCALAPPDATA%\Xuthenticator, Xuthenticator.exe) is never touched. Everything is written to
artifacts\test: a self-contained folder build, a single-file portable exe and a portable zip.

.PARAMETER Version
Optional informational version override (for example 1.3.0-test). Defaults to the version in the project file.

.PARAMETER Configuration
Build configuration (default Release). TestBuild=true is always passed explicitly.

.PARAMETER Runtime
.NET runtime identifier (default win-x64).

.PARAMETER OutputRoot
Directory that receives the test artifacts (default artifacts\test).

.PARAMETER SkipTests
Skip running the core test suite before packaging.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File build\build-test.ps1
#>
[CmdletBinding()]
param(
    [string]$Version = "",
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputRoot = "",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+([-.][0-9A-Za-z.-]+)?$') {
    throw "Version must look like Major.Minor.Patch or a prerelease such as 1.3.0-test. Got '$Version'."
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if (-not $OutputRoot) { $OutputRoot = Join-Path $repoRoot "artifacts\test" }
$outDir = $OutputRoot
$appDir = Join-Path $outDir "publish"
$singleDir = Join-Path $outDir "publish-single"
$appProject = Join-Path $repoRoot "src\Xuthenticator.App\Xuthenticator.App.csproj"
$testProject = Join-Path $repoRoot "tests\Xuthenticator.Core.Tests\Xuthenticator.Core.Tests.csproj"
$exeName = "XuthenticatorTest.exe"

function Invoke-Checked {
    param([string]$Description, [scriptblock]$Body)
    Write-Host "==> $Description"
    & $Body
    if ($LASTEXITCODE -ne 0) { throw "$Description failed with exit code $LASTEXITCODE" }
}

if (Test-Path $outDir) {
    Write-Host "==> Cleaning $outDir"
    Remove-Item -Recurse -Force $outDir
}
New-Item -ItemType Directory -Force -Path $appDir, $singleDir | Out-Null

if (-not $SkipTests) {
    Invoke-Checked "Running core tests" {
        dotnet test $testProject -c $Configuration --nologo --verbosity minimal
    }
}

$commonPublishArgs = @(
    "-c", $Configuration,
    "-r", $Runtime,
    "--self-contained", "true",
    "-p:TestBuild=true",
    "-p:DebugType=none",
    "-p:DebugSymbols=false",
    "--nologo",
    "--verbosity", "minimal"
)
if ($Version) {
    $commonPublishArgs += "-p:Version=$Version"
}

Invoke-Checked "Publishing self-contained test build folder" {
    dotnet publish $appProject @commonPublishArgs -p:PublishSingleFile=false -o $appDir
}

foreach ($doc in @("LICENSE", "THIRD_PARTY_NOTICES.md")) {
    Copy-Item (Join-Path $repoRoot $doc) (Join-Path $appDir $doc) -Force
}

$folderExe = Join-Path $appDir $exeName
if (-not (Test-Path $folderExe)) { throw "Test publish did not produce $folderExe" }

Invoke-Checked "Publishing single-file portable test exe" {
    dotnet publish $appProject @commonPublishArgs -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $singleDir
}

$singleExe = Join-Path $singleDir $exeName
if (-not (Test-Path $singleExe)) { throw "Single-file test publish did not produce $singleExe" }
$portableExe = Join-Path $outDir "XuthenticatorTest-portable.exe"
Move-Item $singleExe $portableExe -Force
Remove-Item -Recurse -Force $singleDir

$portableZip = Join-Path $outDir "XuthenticatorTest-portable.zip"
Write-Host "==> Creating portable zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($appDir, $portableZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host ""
Write-Host "Test build artifacts in $outDir :"
Get-ChildItem $outDir -File | Sort-Object Name | ForEach-Object {
    "{0,10:N1} MB  {1}" -f ($_.Length / 1MB), $_.Name
}
Write-Host "Folder build: $folderExe"
Write-Host "Data folder:  $(Join-Path $env:LOCALAPPDATA 'XuthenticatorTest')"
