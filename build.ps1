param([string]$OutDir=$PSScriptRoot,[switch]$Check)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
$framework=Join-Path $env:WINDIR Microsoft.NET\Framework64\v4.0.30319
$flags=@('/nologo','/optimize+','/platform:anycpu',"/lib:$framework\WPF",'/r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,System.Windows.Forms.dll','/resource:Main.xaml,Main.xaml')
if($Check){$flags+=@('/target:exe','/main:Checks',"/out:$OutDir\Check.exe","Checks.cs","TransferTests.cs","DirectTests.cs")}
else{$flags+=@('/target:winexe',"/out:$OutDir\寻包.exe",'/win32icon:Pack.ico')}
& "$framework\csc.exe" @flags /codepage:65001 /r:System.IO.Compression.dll,System.Web.Extensions.dll,System.Net.Http.dll,System.Xml.Linq.dll /resource:Products.tsv,Products.tsv App.cs Bridge.cs PageLinks.cs DirectLink.cs Engine.cs ApkInfo.cs Index.cs Transfer.cs DownloadView.cs Discovery.cs Sources.cs Inspector.cs Workspace.cs
if($LASTEXITCODE){throw '编译失败'}
}finally{Pop-Location}

