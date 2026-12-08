# Gera dist\DeskFences-Setup.exe: instalador unico, que nao exige .NET na maquina de destino.
$ErrorActionPreference = 'Stop'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "$env:ProgramFiles\dotnet\dotnet.exe" }

$temp = Join-Path $PSScriptRoot 'dist\publish'
& $dotnet publish "$PSScriptRoot\DeskFences.csproj" -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $temp -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'A publicacao falhou.' }

Copy-Item "$temp\DeskFences.exe" "$PSScriptRoot\dist\DeskFences-Setup.exe" -Force
Remove-Item $temp -Recurse -Force
Get-Item "$PSScriptRoot\dist\DeskFences-Setup.exe" |
    ForEach-Object { "{0} ({1:N0} MB)" -f $_.FullName, ($_.Length / 1MB) }
