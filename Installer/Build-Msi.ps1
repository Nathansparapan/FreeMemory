param(
    [string]$OutputDirectory,
    [string]$RuntimeVersion = '10.0.16',
    [string]$WixPath
)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Build-WixMsi.ps1') -OutputDirectory $OutputDirectory -RuntimeVersion $RuntimeVersion -WixPath $WixPath
