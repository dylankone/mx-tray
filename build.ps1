$ErrorActionPreference = 'Stop'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$outExe = Join-Path $dir 'MXTray.exe'
$sources = @(
    (Join-Path $dir 'Config.cs'),
    (Join-Path $dir 'HidppClient.cs'),
    (Join-Path $dir 'TrayApp.cs'),
    (Join-Path $dir 'Program.cs')
)

& $csc /nologo /target:winexe /optimize+ "/out:$outExe" `
    /r:System.Windows.Forms.dll `
    /r:System.Drawing.dll `
    /r:System.Web.Extensions.dll `
    @sources

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$info = Get-Item $outExe
"Built $($info.FullName) ($([math]::Round($info.Length / 1KB, 1)) KB)"
