param([Parameter(Mandatory)][string]$Studio,[switch]$MeasurePreview)
$ErrorActionPreference='Stop'
$project=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$session=(New-Item -ItemType Directory -Path (Join-Path $project ('work/check-'+[guid]::NewGuid().ToString('N'))) -Force).FullName
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$runner=Join-Path $session 'CreatorExchangeChecks.exe'
& $compiler /nologo /target:exe /platform:x64 /codepage:65001 /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll "/out:$runner" (Join-Path $PSScriptRoot 'CreatorExchangeChecks.cs')
if ($LASTEXITCODE) {throw 'Test compilation failed'}
$options=@((Resolve-Path $Studio).Path,(Join-Path $session 'profile'),(Join-Path $project 'assets/default.png'))
if ($MeasurePreview) {$options+='--measure-preview'}
& $runner @options
if ($LASTEXITCODE) {throw 'Native studio check failed'}
