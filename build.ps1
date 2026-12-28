$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location $here
try {
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /utf8output `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.dll `
        /out:AgyLock.exe AgyLock.cs
    if ($LASTEXITCODE -ne 0) { throw "csc failed: $LASTEXITCODE" }
    Write-Output "Built: $(Join-Path $here 'AgyLock.exe')"
} finally { Pop-Location }
