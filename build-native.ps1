$ErrorActionPreference = "Stop"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe bulunamadi: $csc"
}
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root "native\RedPcHelper.cs"
$out = Join-Path $root "native\redpc-helper.exe"

& $csc /nologo /optimize+ /platform:x64 /target:exe `
    /r:System.Web.Extensions.dll `
    /r:Microsoft.VisualBasic.dll `
    /r:System.Windows.Forms.dll `
    /out:$out $src

if ($LASTEXITCODE -ne 0) {
    throw "C# derleme hatasi (kod: $LASTEXITCODE)"
}
Write-Host "Derlendi: $out ($((Get-Item $out).Length) bayt)"
