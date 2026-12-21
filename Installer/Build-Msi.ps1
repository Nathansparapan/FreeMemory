param(
    [string]$OutputDirectory,
    [string]$RuntimeVersion = '10.0.16'
)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Build-TestMsi.ps1') -Distribution -OutputDirectory $OutputDirectory -RuntimeVersion $RuntimeVersion
