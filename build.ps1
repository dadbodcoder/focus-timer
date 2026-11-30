# Builds OverlayTimer.exe using the C# compiler that ships with Windows (.NET Framework 4.x). No SDK needed.
$ErrorActionPreference = 'Stop'
$fw  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$wpf = Join-Path $fw 'WPF'
$out = Join-Path $PSScriptRoot 'OverlayTimer.exe'

& $csc /nologo /target:winexe /optimize+ /codepage:65001 "/out:$out" `
    "/r:$wpf\PresentationFramework.dll" "/r:$wpf\PresentationCore.dll" "/r:$wpf\WindowsBase.dll" `
    /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    (Join-Path $PSScriptRoot 'src\OverlayTimer.cs')

if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Built $out"
