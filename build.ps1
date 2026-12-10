$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = Join-Path $PSScriptRoot "AkkuTray.cs"
$out = Join-Path $PSScriptRoot "AkkuTray.exe"

& $csc /nologo /target:winexe /platform:x64 /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:$out $src
if ($LASTEXITCODE -eq 0) {
    Write-Host "Build erfolgreich: $out" -ForegroundColor Green
} else {
    Write-Error "Build fehlgeschlagen (Exit-Code $LASTEXITCODE)"
}
