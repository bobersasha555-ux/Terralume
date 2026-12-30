param(
    [string]$Version = "",
    [string]$Notes = "Обновление TerraLume.",
    [string]$DownloadUrl = "https://github.com/bobersasha555-ux/Terralume/releases/download/Terralume/TerraLumeSetup.exe",
    [string]$OutDir = "",
    [switch]$NoDesktopCopy
)

$ErrorActionPreference = "Stop"
$src = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Version)) {
    $verFile = Join-Path $src "VERSION.txt"
    if (Test-Path $verFile) {
        $Version = (Get-Content $verFile -Raw -Encoding UTF8).Trim()
    } else {
        $Version = "1.0.0"
    }
}

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$lib = Join-Path $src "lib"
$ico = Join-Path $src "assets\terralume.ico"
if (-not (Test-Path $ico)) {
    $ico = Join-Path (Split-Path $src -Parent) "terralume.ico"
}
$relDir = if ([string]::IsNullOrWhiteSpace($OutDir)) { Join-Path (Split-Path $src -Parent) "release" } else { $OutDir }
$distDir = Join-Path (Split-Path $src -Parent) "dist_cs"
$desktopExe = Join-Path ([Environment]::GetFolderPath("Desktop")) "TerraLume.exe"
$desktopSetup = Join-Path ([Environment]::GetFolderPath("Desktop")) "TerraLumeSetup.exe"

New-Item -ItemType Directory -Force -Path $relDir | Out-Null
if (-not $NoDesktopCopy) {
    New-Item -ItemType Directory -Force -Path $distDir | Out-Null
}

# Обновляем номер версии в AutoUpdater.cs и TerraLumeInstaller.cs
$auPath = Join-Path $src "AutoUpdater.cs"
$inPath = Join-Path $src "Installer\TerraLumeInstaller.cs"
(Get-Content $auPath -Raw -Encoding UTF8) -replace 'public const string CurrentVersion = "[^"]+";', "public const string CurrentVersion = `"$Version`";" | Set-Content $auPath -Encoding UTF8 -NoNewline
(Get-Content $inPath -Raw -Encoding UTF8) -replace 'public const string Version = "[^"]+";', "public const string Version = `"$Version`";" | Set-Content $inPath -Encoding UTF8 -NoNewline

# Закрываем запущенные процессы перед сборкой (только локально)
if (-not $NoDesktopCopy) {
    Get-Process -Name "TerraLume" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-Process -Name "TerraLumeSetup" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 300
}

# 1) Сборка TerraLume.exe
$outApp = Join-Path $relDir "TerraLume.exe"
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /platform:x64 `
    /win32icon:"$ico" `
    /out:"$outApp" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Security.dll `
    /r:"$lib\Microsoft.Web.WebView2.Core.dll" /r:"$lib\Microsoft.Web.WebView2.WinForms.dll" `
    /resource:"$lib\Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.Core.dll" `
    /resource:"$lib\Microsoft.Web.WebView2.WinForms.dll,Microsoft.Web.WebView2.WinForms.dll" `
    /resource:"$lib\WebView2Loader.dll,WebView2Loader.dll" `
    /resource:"$src\assets\cat_easter.jpg,cat_easter.jpg" `
    (Join-Path $src "Program.cs") (Join-Path $src "AppSettings.cs") (Join-Path $src "AuthService.cs") `
    (Join-Path $src "FaviconResolver.cs") (Join-Path $src "Suggestions.cs") (Join-Path $src "PinnedBar.cs") `
    (Join-Path $src "SearchEngine.cs") (Join-Path $src "TabStrip.cs") (Join-Path $src "AiSidebar.cs") `
    (Join-Path $src "VpnProxy.cs") (Join-Path $src "AdBlocker.cs") (Join-Path $src "Antivirus.cs") (Join-Path $src "BgMusic.cs") (Join-Path $src "MiniPlayerBar.cs") (Join-Path $src "PopoverAnimator.cs") (Join-Path $src "ReaderMode.cs") (Join-Path $src "PageTranslator.cs") (Join-Path $src "BrowserTools.cs") (Join-Path $src "SeasonWallpapers.cs") (Join-Path $src "AutoUpdater.cs") (Join-Path $src "ChatBackend.cs") `
    (Join-Path $src "MainForm.cs")
if ($LASTEXITCODE -ne 0) { throw "TerraLume.exe build failed" }

if (-not $NoDesktopCopy) {
    Copy-Item $outApp (Join-Path $distDir "TerraLume.exe") -Force
    Copy-Item $outApp $desktopExe -Force
}

# 2) Сборка TerraLumeSetup.exe (со встроенным TerraLume.exe)
$outSetup = Join-Path $relDir "TerraLumeSetup.exe"
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /platform:x64 `
    /win32icon:"$ico" `
    /out:"$outSetup" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /resource:"$outApp,TerraLume.exe" `
    (Join-Path $src "Installer\TerraLumeInstaller.cs")
if ($LASTEXITCODE -ne 0) { throw "TerraLumeSetup.exe build failed" }

if (-not $NoDesktopCopy) {
    Copy-Item $outSetup $desktopSetup -Force
}

# 3) Генерация version.json + SHA-256
$appHash = (Get-FileHash $outApp -Algorithm SHA256).Hash.ToLowerInvariant()
$setupHash = (Get-FileHash $outSetup -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest = @{
    version = $Version
    url = $DownloadUrl
    sha256 = $setupHash
    app_sha256 = $appHash
    notes = $Notes
    released_at = (Get-Date).ToString("s")
} | ConvertTo-Json -Depth 3
$manifestPath = Join-Path $relDir "version.json"
[System.IO.File]::WriteAllText($manifestPath, $manifest, (New-Object System.Text.UTF8Encoding($false)))

Write-Output ("RELEASE_OK v" + $Version)
Write-Output ("  APP   size=" + (Get-Item $outApp).Length + " sha256=" + $appHash)
Write-Output ("  SETUP size=" + (Get-Item $outSetup).Length + " sha256=" + $setupHash)
Write-Output ("  MANIFEST=" + $manifestPath)
