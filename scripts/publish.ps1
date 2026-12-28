param(
    [string]$Runtime = "win-x64",
    [string]$OutputDirectory = "dist\EchoClip",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$container = Split-Path -Parent $root
$localCandidates = @(
    (Join-Path $root ".tools\dotnet\dotnet.exe"),
    (Join-Path $container ".tools\dotnet\dotnet.exe")
)
$localDotnet = $localCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
$dotnet = if ($localDotnet) { $localDotnet } else { (Get-Command dotnet -ErrorAction SilentlyContinue).Source }
if (-not $dotnet) {
    throw "The .NET 10 SDK was not found. Install it or place it under .tools\dotnet (repository root or parent container)."
}

$toolHome = if ($localDotnet) { Split-Path -Parent (Split-Path -Parent $localDotnet) } else { Join-Path $root ".tools" }
$tempHome = Join-Path (Split-Path -Parent $toolHome) ".tmp"
$env:DOTNET_ROOT = Split-Path -Parent $dotnet
$env:DOTNET_CLI_HOME = Join-Path $toolHome "dotnet-home"
$env:NUGET_PACKAGES = Join-Path $toolHome "nuget-cache"
$env:APPDATA = Join-Path $toolHome "appdata\Roaming"
$env:LOCALAPPDATA = Join-Path $toolHome "appdata\Local"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
$env:TEMP = Join-Path $tempHome "dotnet-temp"
$env:TMP = $env:TEMP
foreach ($directory in @($env:DOTNET_CLI_HOME, $env:NUGET_PACKAGES, $env:APPDATA, $env:LOCALAPPDATA, $env:TEMP)) {
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
}

$config = Join-Path $root "NuGet.Config"
$out = Join-Path $root $OutputDirectory
$distRoot = [IO.Path]::GetFullPath((Join-Path $root "dist"))
$outFull = [IO.Path]::GetFullPath($out)

if (-not $SkipTests) {
    & $dotnet test (Join-Path $root "tests\EchoClip.Core.Tests\EchoClip.Core.Tests.csproj") `
        -c Release --nologo -v:minimal "-p:RestoreConfigFile=$config"
    if ($LASTEXITCODE -ne 0) {
        throw "Core tests failed; publish aborted."
    }
}

if (Test-Path -LiteralPath $outFull) {
    if (-not $outFull.StartsWith($distRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean a path outside the dist directory: $outFull"
    }
    Remove-Item -LiteralPath $outFull -Recurse -Force
}

& $dotnet publish (Join-Path $root "src\EchoClip\EchoClip.csproj") `
    -c Release -r $Runtime --self-contained true -p:Platform=x64 `
    -p:WindowsAppSDKSelfContained=true "-p:RestoreConfigFile=$config" `
    -o $outFull --nologo -v:minimal
if ($LASTEXITCODE -ne 0) {
    throw "EchoClip publish failed."
}

# Source-link PDBs are not needed for the end-user payload.
Get-ChildItem -LiteralPath $outFull -Filter "EchoClip*.pdb" -File | Remove-Item -Force

$files = Get-ChildItem -LiteralPath $outFull -Recurse -File
$totalMb = [Math]::Round(($files | Measure-Object Length -Sum).Sum / 1MB, 1)
Write-Host "Published EchoClip $Runtime to $outFull ($($files.Count) files, $totalMb MB)."
