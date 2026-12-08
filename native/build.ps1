# Compila native\out\TaskbarBackdrop.dll (requer as ferramentas de C++ do Visual Studio e o SDK do Windows).
$ErrorActionPreference = 'Stop'
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'Ferramentas de C++ do Visual Studio nao encontradas.' }

$out = Join-Path $PSScriptRoot 'out'
New-Item -ItemType Directory -Force $out | Out-Null

# Um arquivo .cmd evita os problemas de aspas ao chamar o cmd.
$script = Join-Path $out 'compilar.cmd'
Set-Content $script -Encoding Default -Value @"
@echo off
call "$vs\VC\Auxiliary\Build\vcvars64.bat" >nul
cl /nologo /LD /std:c++20 /EHsc /MT /O2 /W3 /utf-8 /DUNICODE /D_UNICODE "$PSScriptRoot\TaskbarBackdrop.cpp" /Fo"$out\\" /Fe"$out\TaskbarBackdrop.dll" /link /EXPORT:DllGetClassObject,PRIVATE /EXPORT:DllCanUnloadNow,PRIVATE windowsapp.lib user32.lib ole32.lib dxguid.lib
"@
& $script
if ($LASTEXITCODE -ne 0) { throw 'A compilacao do componente da barra de tarefas falhou.' }
