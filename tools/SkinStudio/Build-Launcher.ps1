[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$out=[IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)).FullName
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$sources=Get-ChildItem (Join-Path $PSScriptRoot 'native/*.cs') | Where-Object Name -ne 'StudioLauncher.cs' | ForEach-Object FullName
$sources+=Join-Path $PSScriptRoot '../skin/ClothingProfile.cs'
$sources+=Join-Path $PSScriptRoot '../distribution/ProfileBackup.cs'
$wpf=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/WPF'
$manifest=Join-Path $PSScriptRoot 'native/desktop.manifest'
$guide=(Resolve-Path (Join-Path $PSScriptRoot 'creator/*.md')).Path
$sample=(Resolve-Path (Join-Path $PSScriptRoot 'creator/*.blockskin')).Path
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /utf8output /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xaml.dll "/r:$wpf/PresentationCore.dll" "/r:$wpf/WindowsBase.dll" "/win32manifest:$manifest" "/resource:$guide,CreatorGuide" "/resource:$sample,CreatorSample" "/out:$out/SkinStudio.exe" @sources
if($LASTEXITCODE -ne 0){throw 'SkinStudio.exe build failed.'}
