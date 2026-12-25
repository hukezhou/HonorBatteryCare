param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "bin"
$exe = Join-Path $out "BatteryCare.exe"

$helperBuild = Join-Path $PSScriptRoot "FindPhoneHelper\build.ps1"
if (Test-Path $helperBuild) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File $helperBuild
    if ($LASTEXITCODE -ne 0) { throw "find phone helper build failed" }
}

& dotnet build (Join-Path $PSScriptRoot "BatteryCare.csproj") -c $Configuration -o $out
if ($LASTEXITCODE -ne 0) { throw "build failed" }

Copy-Item $exe (Join-Path $root "BatteryCare.exe") -Force
$config = Join-Path $out "BatteryCare.exe.config"
if (Test-Path $config) { Copy-Item $config (Join-Path $root "BatteryCare.exe.config") -Force }
Write-Host "已生成：$(Join-Path $root 'BatteryCare.exe')"
