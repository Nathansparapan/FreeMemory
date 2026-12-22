param([Parameter(Mandatory=$true)][string]$OutputDirectory, [switch]$RunTests)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio Build Tools with C++ x64 is required.' }
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Visual Studio C++ x64 tools not found.' }
$vcVersion = (Get-Content -LiteralPath (Join-Path $vs 'VC/Auxiliary/Build/Microsoft.VCToolsVersion.default.txt') -Raw).Trim()
$vc = Join-Path $vs "VC/Tools/MSVC/$vcVersion"
$compiler = Join-Path $vc 'bin/Hostx64/x64/cl.exe'
$kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10'
$sdk = Get-ChildItem -LiteralPath (Join-Path $kits 'Include') -Directory | Where-Object {
    (Test-Path -LiteralPath (Join-Path $_.FullName 'um/Windows.h')) -and
    (Test-Path -LiteralPath (Join-Path $kits "Lib/$($_.Name)/um/x64/msi.lib")) -and
    (Test-Path -LiteralPath (Join-Path $kits "Lib/$($_.Name)/ucrt/x64/libucrt.lib"))
} | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$sdk) { throw 'Compatible Windows SDK headers and x64 libraries not found.' }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$destination = (Resolve-Path -LiteralPath $OutputDirectory).Path
$includes = @("/I$vc\include", "/I$($sdk.FullName)\shared", "/I$($sdk.FullName)\um", "/I$($sdk.FullName)\ucrt")
$libraries = @("/LIBPATH:$vc\lib\x64", "/LIBPATH:$kits\Lib\$($sdk.Name)\um\x64", "/LIBPATH:$kits\Lib\$($sdk.Name)\ucrt\x64")
$options = @('/nologo','/std:c++17','/EHsc','/MT','/W4','/O2','/DUNICODE','/D_UNICODE','/DWIN32_LEAN_AND_MEAN','/D_WIN32_WINNT=0x0A00')
$originalPath = $env:Path
try {
    $env:Path = "$vc\bin\Hostx64\x64;$originalPath"
    & $compiler @options @includes /LD "/Fo$destination\LaunchGuard.obj" "/Fe$destination\LaunchGuard.dll" (Join-Path $PSScriptRoot 'LaunchGuard.cpp') /link @libraries "/IMPLIB:$destination\LaunchGuard.lib" msi.lib advapi32.lib user32.lib shell32.lib ole32.lib uuid.lib wtsapi32.lib
    if ($LASTEXITCODE -ne 0) { throw 'Native launch guard build failed.' }
    if ($RunTests) {
        & $compiler @options @includes "/Fo$destination\LaunchGuardTests.obj" "/Fe$destination\LaunchGuardTests.exe" (Join-Path $root 'Tests/LaunchGuardTests.cpp') /link @libraries
        if ($LASTEXITCODE -ne 0) { throw 'Native launch guard tests build failed.' }
        & (Join-Path $destination 'LaunchGuardTests.exe')
        if ($LASTEXITCODE -ne 0) { throw 'Native launch guard tests failed.' }
    }
}
finally { $env:Path = $originalPath }
