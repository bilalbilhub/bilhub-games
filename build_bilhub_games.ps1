$ErrorActionPreference = "Continue"
Set-Location -Path $PSScriptRoot

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host "   BILHUB GAMES - BUILD LAUNCHER" -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan

$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnetCmd) {
    Write-Host "جاري تثبيت .NET 8 SDK عبر winget..." -ForegroundColor Yellow
    winget install --id Microsoft.DotNet.SDK.8 --exact --accept-source-agreements --accept-package-agreements
    $mPath = [System.Environment]::GetEnvironmentVariable("Path", "Machine")
    $uPath = [System.Environment]::GetEnvironmentVariable("Path", "User")
    $env:Path = "$mPath;$uPath"
}

$outDir = Join-Path $PSScriptRoot "dist"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

dotnet publish ".\BilhubGamesApp\BilhubGamesApp.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $outDir

Write-Host ""
Write-Host "تم تجهيز برنامج بيل هاب قيمز في المجلد: $outDir" -ForegroundColor Green
Read-Host "اضغط Enter للخروج"
