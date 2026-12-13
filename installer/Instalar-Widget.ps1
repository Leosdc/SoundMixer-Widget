# ==============================================================================
# SoundMixer Widget - Instalador para Windows 11
# ==============================================================================
# Instala o widget isoladamente em %LOCALAPPDATA%\Programs\SoundMixerWidget,
# cria atalhos e configura a inicializacao automatica com o Windows.
# ==============================================================================

[CmdletBinding()]
param(
    [switch]$Silent,
    [switch]$NoAutoStart
)

$ErrorActionPreference = "Stop"
$Host.UI.RawUI.WindowTitle = "Instalador - SoundMixer Widget para Windows 11"

Write-Host ""
Write-Host " ============================================================" -ForegroundColor Cyan
Write-Host "   SOUNDMIXER WIDGET - INSTALADOR PARA WINDOWS 11" -ForegroundColor White
Write-Host " ============================================================" -ForegroundColor Cyan
Write-Host ""

$scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$rootDir = Split-Path -Parent $scriptDir

$candidateDirs = @(
    (Join-Path $rootDir "build\widget"),
    (Join-Path $rootDir "src\bin\Release\net10.0-windows"),
    (Join-Path $rootDir "src\bin\Debug\net10.0-windows"),
    $scriptDir
)

$sourceDir = $null
foreach ($dir in $candidateDirs) {
    if ($dir -and (Test-Path (Join-Path $dir "SoundMixerWidget.exe"))) {
        $sourceDir = (Resolve-Path $dir).Path
        break
    }
}

if (-not $sourceDir) {
    Write-Host " [*] Binario nao encontrado. Compilando projeto em modo Release..." -ForegroundColor Yellow
    $csproj = Join-Path $rootDir "src\SoundMixerWidget.csproj"
    $outDir = Join-Path $rootDir "build\widget"
    dotnet build $csproj -c Release -o $outDir
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $outDir "SoundMixerWidget.exe"))) {
        Write-Host " [ERRO] Falha ao compilar SoundMixerWidget." -ForegroundColor Red
        exit 1
    }
    $sourceDir = (Resolve-Path $outDir).Path
}

$installDir = Join-Path $env:LOCALAPPDATA "Programs\SoundMixerWidget"
Write-Host " [*] Diretorio de instalacao: $installDir" -ForegroundColor Cyan
Write-Host " [*] Origem dos binarios:     $sourceDir" -ForegroundColor DarkGray

# Encerrar processo anterior se estiver rodando
$running = Get-Process -Name "SoundMixerWidget" -ErrorAction SilentlyContinue
if ($running) {
    Write-Host " [*] Encerrando instancia anterior..." -ForegroundColor Yellow
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 800
}

# Copiar arquivos
New-Item -ItemType Directory -Path $installDir -Force | Out-Null
$filesToCopy = Get-ChildItem -Path $sourceDir -File | Where-Object {
    $_.Extension -ne ".pdb" -and $_.Extension -ne ".bat" -and $_.Extension -ne ".ps1" -and $_.Extension -ne ".md"
}

foreach ($file in $filesToCopy) {
    Copy-Item -Path $file.FullName -Destination $installDir -Force
}

$installedExe = Join-Path $installDir "SoundMixerWidget.exe"
if (-not (Test-Path $installedExe)) {
    Write-Host " [ERRO] SoundMixerWidget.exe nao encontrado apos copia." -ForegroundColor Red
    exit 1
}
Write-Host " [OK] Arquivos instalados com sucesso!" -ForegroundColor Green

# Criar atalhos
$wsh = New-Object -ComObject WScript.Shell
$iconPath = Join-Path $installDir "icon.ico"

$desktopLnk = Join-Path ([Environment]::GetFolderPath("Desktop")) "SoundMixer Widget.lnk"
$scDesktop = $wsh.CreateShortcut($desktopLnk)
$scDesktop.TargetPath = $installedExe
$scDesktop.WorkingDirectory = $installDir
$scDesktop.Description = "Widget nativo de Mixer de Volume para Windows 11"
if (Test-Path $iconPath) { $scDesktop.IconLocation = "$iconPath,0" }
$scDesktop.Save()

$startLnk = Join-Path (Join-Path ([Environment]::GetFolderPath("StartMenu")) "Programs") "SoundMixer Widget.lnk"
$scStart = $wsh.CreateShortcut($startLnk)
$scStart.TargetPath = $installedExe
$scStart.WorkingDirectory = $installDir
$scStart.Description = "Widget nativo de Mixer de Volume para Windows 11"
if (Test-Path $iconPath) { $scStart.IconLocation = "$iconPath,0" }
$scStart.Save()
Write-Host " [OK] Atalhos criados (Area de Trabalho e Menu Iniciar)." -ForegroundColor Green

# Configurar inicializacao automatica com o Windows
if (-not $NoAutoStart) {
    $runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
    Set-ItemProperty -Path $runKey -Name "SoundMixerWidget" -Value "`"$installedExe`""
    Write-Host " [OK] Inicializacao automatica com o Windows ativada!" -ForegroundColor Green
}

# Iniciar o widget
Write-Host " [*] Iniciando SoundMixer Widget..." -ForegroundColor Cyan
Start-Process -FilePath $installedExe -WorkingDirectory $installDir
Write-Host ""
Write-Host " [CONCLUIDO] SoundMixer Widget esta rodando na Barra de Tarefas!" -ForegroundColor Green
Write-Host ""
