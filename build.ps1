param([switch]$Test,[switch]$TestLayer)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$opts=@('/nologo','/codepage:65001','/optimize+','/platform:x64','/resource:ranks.gz,ranks','/resource:LICENSE.tiktoken,license','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll','/r:System.Web.Extensions.dll')
foreach($dll in 'UIAutomationClient','UIAutomationTypes','WindowsBase','PresentationFramework','PresentationCore'){
    $opts+="/r:$framework\WPF\$dll.dll"
}
if($Test){$opts+='/out:Probe.exe','Test.cs','Frame.cs','Replay.cs'}
else{
    if($TestLayer){$opts+='/target:exe','/out:LayerProbe.exe','/main:LayerProbe','LayerProbe.cs'}
    else{$opts+='/target:winexe','/out:CodexMeter4.4.1.exe'}
    $opts+='/resource:View.xaml,view','/win32icon:Meter.ico','App.cs','Graphs.cs','Frame.cs','Panels.cs','Overlay.cs','TopLayer.cs'
}
& "$framework\csc.exe" @opts Data.cs Reader.cs Stats.cs Live.cs Predictor.cs Capture.cs Totals.cs
if($LASTEXITCODE){throw "Build failed"}

