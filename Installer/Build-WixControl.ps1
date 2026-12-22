param([string]$OutputDirectory, [string]$WixPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'dist/qa' }
if (!$WixPath) { $WixPath = Join-Path $root '.local/wix/wix.exe' }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$source = Join-Path $PSScriptRoot 'Wix'
$output = Join-Path $OutputDirectory 'FreeMemory-QA-Control-x64.msi'
& $WixPath build (Join-Path $source 'Control.wxs') -arch x64 -culture pt-BR -ext WixToolset.UI.wixext -d "ProbePath=$(Join-Path $source 'Probe.txt')" -d "InformationPath=$(Join-Path $source 'Information.rtf')" -out $output
if ($LASTEXITCODE) { throw 'WiX control build failed' }
Get-FileHash -LiteralPath $output -Algorithm SHA256
