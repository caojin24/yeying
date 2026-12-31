$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$cs='C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $cs /nologo /optimize+ /platform:x64 /target:exe /codepage:65001 /out:夜莺\处理器.exe /r:夜莺\NAudio.dll /r:夜莺\sherpa-onnx.dll src\Parts.cs src\Worker.cs
if ($LASTEXITCODE -ne 0){exit 1}
$net='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$cs="$net\csc.exe"
$params=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/target:winexe','/out:夜莺\夜莺.exe','/r:夜莺\NAudio.dll',"/r:$net\WPF\WindowsBase.dll","/r:$net\WPF\PresentationCore.dll","/r:$net\WPF\PresentationFramework.dll",'/r:System.Web.Extensions.dll','/r:System.Xaml.dll','/r:System.IO.Compression.dll','/res:src\Pop.xaml,pop','/res:src\Bird.xaml,bird','/res:src\Library.xaml,library','/res:src\Summary.xaml,summary')
if(Test-Path deps\bird.ico){$params+='/win32icon:deps\bird.ico'}
& $cs @params src\App.cs src\Claude.cs src\Summary.cs src\Actions.cs src\Library.cs src\Recycle.cs src\Capture.cs src\Parts.cs src\Export.cs
if ($LASTEXITCODE -ne 0){exit 1}


