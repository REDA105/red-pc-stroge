$ErrorActionPreference = "Stop"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe bulunamadi: $csc"
}

$root     = Split-Path -Parent $MyInvocation.MyCommand.Path
$ico      = Join-Path $root "native\app.ico"
$manifest = Join-Path $root "native\app.manifest"
$libDir   = Join-Path $root "native\lib"
$pub      = Join-Path $root "public"
$distDir  = Join-Path $root "dist"
New-Item -ItemType Directory -Force -Path $distDir | Out-Null
$out      = Join-Path $distDir "RED Pc Stroge.exe"
$rootOut  = Join-Path $root "RED Pc Stroge.exe"

if (-not (Test-Path $ico)) {
    & powershell -ExecutionPolicy Bypass -File (Join-Path $root "native\make-icon.ps1")
}

$wvCore   = Join-Path $libDir "Microsoft.Web.WebView2.Core.dll"
$wvForms  = Join-Path $libDir "Microsoft.Web.WebView2.WinForms.dll"
$wvLoader = Join-Path $libDir "WebView2Loader.dll"

foreach ($dll in @($wvCore, $wvForms, $wvLoader)) {
    if (-not (Test-Path $dll)) {
        throw "WebView2 SDK dosyasi eksik: $dll"
    }
}

$sources = @(
    (Join-Path $root "native\RedPcStrogeApp.cs"),
    (Join-Path $root "native\MainWindow.cs"),
    (Join-Path $root "native\UpdateEngine.cs")
)

$resources = @(
    "/resource:$(Join-Path $pub 'index.html'),index.html",
    "/resource:$(Join-Path $pub 'icon.svg'),icon.svg",
    "/resource:$(Join-Path $pub 'css\app.css'),css/app.css",
    "/resource:$(Join-Path $pub 'js\app.js'),js/app.js",
    "/resource:$(Join-Path $pub 'js\charts.js'),js/charts.js",
    "/resource:$(Join-Path $pub 'js\format.js'),js/format.js",
    "/resource:$(Join-Path $pub 'js\icons.js'),js/icons.js",
    "/resource:$wvCore,lib/Microsoft.Web.WebView2.Core.dll",
    "/resource:$wvForms,lib/Microsoft.Web.WebView2.WinForms.dll",
    "/resource:$wvLoader,lib/WebView2Loader.dll"
)

& $csc /nologo /optimize+ /platform:x64 /target:winexe `
    /win32icon:$ico `
    /win32manifest:$manifest `
    /r:System.Web.Extensions.dll `
    /r:Microsoft.VisualBasic.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Drawing.dll `
    /r:System.IO.Compression.dll `
    /r:System.IO.Compression.FileSystem.dll `
    /r:$wvCore `
    /r:$wvForms `
    @resources `
    /out:$out @sources

if ($LASTEXITCODE -ne 0) {
    throw "RED Pc Stroge.exe derleme hatasi (kod: $LASTEXITCODE)"
}

Copy-Item $wvCore   (Join-Path $distDir "Microsoft.Web.WebView2.Core.dll") -Force
Copy-Item $wvForms  (Join-Path $distDir "Microsoft.Web.WebView2.WinForms.dll") -Force
Copy-Item $wvLoader (Join-Path $distDir "WebView2Loader.dll") -Force

try {
    Copy-Item $out $rootOut -Force -ErrorAction Stop
} catch {
    Write-Host "Not: Kok dizindeki eski RED Pc Stroge.exe su an acik oldugu icin guncellenemedi; yeni surum dist\ icinde hazir."
}

$sizeKB = [math]::Round((Get-Item $out).Length / 1KB, 1)
Write-Host "Basariyla derlendi: $out ($sizeKB KB)"
