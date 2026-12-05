$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$wpf = Join-Path $framework 'WPF'
Push-Location -LiteralPath $PSScriptRoot
try {
    & "$framework/csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 `
        '/out:ClockOid.exe' '/resource:ClockWindow.xaml,ClockWindow.xaml' `
        "/reference:$wpf\PresentationFramework.dll" "/reference:$wpf\PresentationCore.dll" `
        "/reference:$wpf\WindowsBase.dll" '/reference:System.Xaml.dll' `
        'ClockOid.cs' 'SegmentDisplay.cs'
    if ($LASTEXITCODE -ne 0) { throw 'ClockOid derlenemedi.' }
} finally {
    Pop-Location
}
