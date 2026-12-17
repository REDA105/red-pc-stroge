param(
    [string]$Version = "2.0.0",
    [string]$ReleaseNotes = "Yerleşik WebView2 masaüstü arayüzü, otomatik yönetici modu ve yerleşik güncelleme merkezi.",
    [string]$DownloadBaseUrl = ""
)

$ErrorActionPreference = "Stop"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe bulunamadi: $csc"
}

$root       = Split-Path -Parent $MyInvocation.MyCommand.Path
$ico        = Join-Path $root "native\app.ico"
$manifest   = Join-Path $root "native\app.manifest"
$libDir     = Join-Path $root "native\lib"
$releaseDir = Join-Path $root "release"

# Sync version strings automatically across C# sources and manifest
$verParts = ($Version -replace '[^0-9.]', '').Split('.') | Where-Object { $_ -ne '' }
while ($verParts.Count -lt 4) { $verParts += '0' }
$ver4 = ($verParts[0..3] -join '.')
foreach ($csFile in @((Join-Path $root "native\RedPcStrogeApp.cs"), (Join-Path $root "native\RedPcStrogeSetup.cs"))) {
    $txt = [System.IO.File]::ReadAllText($csFile, [System.Text.Encoding]::UTF8)
    $txt = [regex]::Replace($txt, 'public const string AppVersion = "[^"]+";', "public const string AppVersion = `"$Version`";")
    $txt = [regex]::Replace($txt, '\[assembly: AssemblyVersion\("[^"]+"\)\]', "[assembly: AssemblyVersion(`"$ver4`")]")
    $txt = [regex]::Replace($txt, '\[assembly: AssemblyFileVersion\("[^"]+"\)\]', "[assembly: AssemblyFileVersion(`"$ver4`")]")
    [System.IO.File]::WriteAllText($csFile, $txt, [System.Text.UTF8Encoding]::new($false))
}
$mTxt = [System.IO.File]::ReadAllText($manifest, [System.Text.Encoding]::UTF8)
$mTxt = [regex]::Replace($mTxt, 'assemblyIdentity version="[^"]+"', "assemblyIdentity version=`"$ver4`"")
[System.IO.File]::WriteAllText($manifest, $mTxt, [System.Text.UTF8Encoding]::new($false))

# 1) Build main native WebView2 desktop executable first
Write-Host "[1/4] RED Pc Stroge.exe derleniyor..."
& powershell -ExecutionPolicy Bypass -File (Join-Path $root "build-exe.ps1")
if ($LASTEXITCODE -ne 0) { throw "Ana uygulama derlemesi basarisiz." }

# 2) Prepare release directory & compressed payload/update zip
Write-Host "[2/4] Guncelleme ve kurulum paketi hazirlaniyor..."
New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null
$stageDir = Join-Path $env:TEMP ("redpc_stage_" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

Copy-Item (Join-Path $root "dist\RED Pc Stroge.exe")               (Join-Path $stageDir "RED Pc Stroge.exe") -Force
Copy-Item (Join-Path $libDir "Microsoft.Web.WebView2.Core.dll")    (Join-Path $stageDir "Microsoft.Web.WebView2.Core.dll") -Force
Copy-Item (Join-Path $libDir "Microsoft.Web.WebView2.WinForms.dll") (Join-Path $stageDir "Microsoft.Web.WebView2.WinForms.dll") -Force
Copy-Item (Join-Path $libDir "WebView2Loader.dll")                 (Join-Path $stageDir "WebView2Loader.dll") -Force
Copy-Item $ico                                                     (Join-Path $stageDir "app.ico") -Force

$bundledUpdateCfg = Join-Path $root "update-config.json"
if (Test-Path $bundledUpdateCfg) {
    Copy-Item $bundledUpdateCfg (Join-Path $stageDir "update-config.json") -Force
}

$updateZipName = "RED-Pc-Stroge-v$Version-update.zip"
$updateZipPath = Join-Path $releaseDir $updateZipName
if (Test-Path $updateZipPath) { Remove-Item -Force $updateZipPath }

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $updateZipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item -Recurse -Force $stageDir

# 3) Compile native Windows Setup Wizard EXE embedding payload.zip
Write-Host "[3/4] RED Pc Stroge Setup.exe derleniyor..."
$setupSrc = Join-Path $root "native\RedPcStrogeSetup.cs"
$setupOut = Join-Path $root "RED Pc Stroge Setup.exe"
$setupRel = Join-Path $releaseDir "RED Pc Stroge Setup.exe"

& $csc /nologo /optimize+ /platform:x64 /target:winexe `
    /win32icon:$ico `
    /win32manifest:$manifest `
    /r:System.Windows.Forms.dll `
    /r:System.Drawing.dll `
    /r:System.IO.Compression.dll `
    /r:System.IO.Compression.FileSystem.dll `
    "/resource:$updateZipPath,payload.zip" `
    /out:$setupOut $setupSrc

if ($LASTEXITCODE -ne 0) {
    throw "RED Pc Stroge Setup.exe derleme hatasi (kod: $LASTEXITCODE)"
}
Copy-Item $setupOut $setupRel -Force

# 4) Generate release/update.json manifest with SHA-256 hash for Auto-Updater
Write-Host "[4/4] release\update.json olusturuluyor..."
$sha256 = (Get-FileHash -Path $updateZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$zipSize = (Get-Item $updateZipPath).Length
$dlUrl = if ([string]::IsNullOrWhiteSpace($DownloadBaseUrl)) {
    $updateZipName
} else {
    $DownloadBaseUrl.TrimEnd('/') + "/" + $updateZipName
}

$manifestObj = [ordered]@{
    version     = $Version
    releaseDate = (Get-Date).ToString("yyyy-MM-dd")
    notes       = $ReleaseNotes
    fileName    = $updateZipName
    fileSize    = $zipSize
    sha256      = $sha256
    downloadUrl = $dlUrl
}
$manifestJson = $manifestObj | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText((Join-Path $releaseDir "update.json"), $manifestJson, [System.Text.UTF8Encoding]::new($false))

$setupSizeMB = [math]::Round((Get-Item $setupOut).Length / 1MB, 2)
$zipSizeMB   = [math]::Round($zipSize / 1MB, 2)
Write-Host ""
Write-Host "=== DERLEME BASARILI ==="
Write-Host "Setup Kurulum Dosyasi : $setupOut ($setupSizeMB MB)"
Write-Host "Guncelleme Paketi     : $updateZipPath ($zipSizeMB MB)"
Write-Host "Guncelleme Manifesti  : $(Join-Path $releaseDir 'update.json')"
Write-Host "SHA-256               : $sha256"
