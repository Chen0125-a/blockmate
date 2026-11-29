param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFile((Resolve-Path -LiteralPath $Setup).Path)
$stream = $assembly.GetManifestResourceStream('Blockmate.msi')
if ($null -eq $stream) { throw 'The installer does not contain a Windows Installer package.' }
try {
    $output = [IO.File]::Open($Destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    try { $stream.CopyTo($output) } finally { $output.Dispose() }
} finally { $stream.Dispose() }
