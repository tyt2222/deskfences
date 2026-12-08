# Para testar mudancas: compila e reabre o app direto da pasta do projeto, sem gerar nem rodar o instalador.
# Para a versao definitiva, use build-installer.ps1.
$ErrorActionPreference = 'Stop'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "$env:ProgramFiles\dotnet\dotnet.exe" }

# O componente em C++ so e recompilado quando muda.
$source = Get-Item "$PSScriptRoot\native\TaskbarBackdrop.cpp"
$component = "$PSScriptRoot\native\out\TaskbarBackdrop.dll"
if (-not (Test-Path $component) -or (Get-Item $component).LastWriteTime -lt $source.LastWriteTime) {
    & "$PSScriptRoot\native\build.ps1"
}

# Pede para o app aberto fechar, o que salva o layout.
$quit = $null
if ([Threading.EventWaitHandle]::TryOpenExisting('DeskFences.Quit', [ref]$quit)) { $quit.Set() | Out-Null }
$running = Get-Process DeskFences -ErrorAction SilentlyContinue
if ($running) {
    $running | Wait-Process -Timeout 5 -ErrorAction SilentlyContinue
    Get-Process DeskFences -ErrorAction SilentlyContinue | Stop-Process -Force
}

& $dotnet build "$PSScriptRoot\DeskFences.csproj" -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'A compilacao falhou.' }

Start-Process "$PSScriptRoot\bin\Release\net8.0-windows\DeskFences.exe"
