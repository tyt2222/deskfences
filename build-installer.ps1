# Gera em dist\:
#   DeskFences-Setup.exe   instalador completo, que nao exige .NET na maquina de destino
#   DeskFences-Setup.zip   o mesmo, compactado, para publicar
#   DeskFences-Instalar.exe instalador pequeno, que baixa a versao mais recente do GitHub
param([string]$Version)
$ErrorActionPreference = 'Stop'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "$env:ProgramFiles\dotnet\dotnet.exe" }

$dist = Join-Path $PSScriptRoot 'dist'
$temp = Join-Path $dist 'publish'
$extra = @()
if ($Version) { $extra += "-p:Version=$Version" }

& "$PSScriptRoot\native\build.ps1"

# Sem EnableCompressionInSingleFile: comprimido, o programa e descompactado na memoria e usa muito mais RAM.
& $dotnet publish "$PSScriptRoot\DeskFences.csproj" -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true `
    -p:DebugType=none -o $temp -nologo -v q @extra
if ($LASTEXITCODE -ne 0) { throw 'A publicacao falhou.' }

Copy-Item "$temp\DeskFences.exe" "$dist\DeskFences-Setup.exe" -Force
Remove-Item $temp -Recurse -Force
Compress-Archive "$dist\DeskFences-Setup.exe" "$dist\DeskFences-Setup.zip" -Force

& $dotnet build "$PSScriptRoot\installer\DeskFences-Instalar.csproj" -c Release -o $temp -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'A compilacao do instalador pequeno falhou.' }
Copy-Item "$temp\DeskFences-Instalar.exe" $dist -Force
Remove-Item $temp -Recurse -Force

Get-ChildItem $dist -File | ForEach-Object { "{0} ({1:N2} MB)" -f $_.FullName, ($_.Length / 1MB) }
