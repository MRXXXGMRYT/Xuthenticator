<#
.SYNOPSIS
Builds Xuthenticator release artifacts: portable zip, single-file portable exe, Inno Setup installer and SHA256SUMS.txt.

.DESCRIPTION
Publishes a self-contained win-x64 build of the WPF app, packages it and (when Inno Setup 6 is available)
compiles installer\Xuthenticator.iss. Everything is written to artifacts\v<Version>\.

.PARAMETER Version
Numeric version in the form Major.Minor.Patch (default 1.1.0).

.PARAMETER IsccPath
Optional explicit path to ISCC.exe (Inno Setup compiler). Auto-detected when omitted.

.PARAMETER SkipInstaller
Build only the portable artifacts and checksums, skipping the Inno Setup installer.

.PARAMETER SkipTests
Skip running the core test suite before packaging.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File build\build-release.ps1 -Version 1.1.0
#>
[CmdletBinding()]
param(
    [string]$Version = "1.1.0",
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputRoot = "",
    [string]$IsccPath = "",
    [switch]$SkipInstaller,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version must be numeric Major.Minor.Patch (for example 1.1.0). Got '$Version'."
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if (-not $OutputRoot) { $OutputRoot = Join-Path $repoRoot "artifacts" }
$outDir = Join-Path $OutputRoot "v$Version"
$appDir = Join-Path $outDir "publish"
$singleDir = Join-Path $outDir "publish-single"
$appProject = Join-Path $repoRoot "src\Xuthenticator.App\Xuthenticator.App.csproj"
$testProject = Join-Path $repoRoot "tests\Xuthenticator.Core.Tests\Xuthenticator.Core.Tests.csproj"
$issFile = Join-Path $repoRoot "installer\Xuthenticator.iss"
$exeName = "Xuthenticator.exe"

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
    "-p:DebugType=none",
    "-p:DebugSymbols=false",
    "-p:Version=$Version",
    "--nologo",
    "--verbosity", "minimal"
)

Invoke-Checked "Publishing self-contained app folder" {
    dotnet publish $appProject @commonPublishArgs -p:PublishSingleFile=false -o $appDir
}

foreach ($doc in @("LICENSE", "THIRD_PARTY_NOTICES.md")) {
    Copy-Item (Join-Path $repoRoot $doc) (Join-Path $appDir $doc) -Force
}

Invoke-Checked "Publishing single-file portable exe" {
    # WPF needs every assembly extracted for the single-file bundle (DirectWriteForwarder is loaded from disk).
    # The runtime is cached after the first launch, so only the very first start pays the extraction cost.
    dotnet publish $appProject @commonPublishArgs -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $singleDir
}

$singleExe = Join-Path $singleDir $exeName
if (-not (Test-Path $singleExe)) { throw "Single-file publish did not produce $singleExe" }
$portableExe = Join-Path $outDir "Xuthenticator-$Version.exe"
Move-Item $singleExe $portableExe -Force
Copy-Item (Join-Path $repoRoot "LICENSE") (Join-Path $singleDir "LICENSE") -Force
Copy-Item (Join-Path $repoRoot "THIRD_PARTY_NOTICES.md") (Join-Path $singleDir "THIRD_PARTY_NOTICES.md") -Force
Remove-Item -Recurse -Force $singleDir

$portableZip = Join-Path $outDir "Xuthenticator-$Version-portable.zip"
Write-Host "==> Creating portable zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($appDir, $portableZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

if (-not $SkipInstaller) {
    if (-not $IsccPath) {
        $candidates = @(
            (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
            (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
            (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
        )
        foreach ($candidate in $candidates) {
            if ($candidate -and (Test-Path $candidate)) { $IsccPath = $candidate; break }
        }
        if (-not $IsccPath) {
            $cmd = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
            if ($cmd) { $IsccPath = $cmd.Source }
        }
    }
    if (-not $IsccPath -or -not (Test-Path $IsccPath)) {
        throw "Inno Setup compiler (ISCC.exe) was not found. Install Inno Setup 6.7+ or pass -IsccPath, or use -SkipInstaller."
    }

    Write-Host "==> Compiling installer with $IsccPath"
    & $IsccPath "/DAppVersion=$Version" "/DSourceDir=$appDir" "/DOutputDir=$outDir" $issFile
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed with exit code $LASTEXITCODE" }

    $installer = Join-Path $outDir "Xuthenticator-Setup-$Version.exe"
    if (-not (Test-Path $installer)) { throw "Installer was not created at $installer" }
}

# Checksums for every release asset (GNU sha256sum compatible: "<hash>  <filename>").
$sumsPath = Join-Path $outDir "SHA256SUMS.txt"
$lines = Get-ChildItem $outDir -File |
    Where-Object { $_.Name -ne "SHA256SUMS.txt" } |
    Sort-Object Name |
    ForEach-Object { "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name }
[System.IO.File]::WriteAllLines($sumsPath, [string[]]$lines, (New-Object System.Text.UTF8Encoding($false)))

Write-Host ""
Write-Host "Release artifacts in $outDir :"
Get-ChildItem $outDir -File | Sort-Object Name | ForEach-Object {
    "{0,10:N1} MB  {1}" -f ($_.Length / 1MB), $_.Name
}
