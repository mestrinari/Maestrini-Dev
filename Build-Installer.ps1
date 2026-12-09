[CmdletBinding()]
param(
    [switch]$SelfContained,
    [switch]$CloseRunning,
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

Write-Host "=== Maestrini Dev — Publicação, Validação de IAs e Instalador ===" -ForegroundColor Cyan

# 1. Verificar se o app está em execução
$running = Get-Process -Name "Maestrini Dev" -ErrorAction SilentlyContinue
if ($running) {
    if ($CloseRunning) {
        Write-Host "[1/6] Encerrando instâncias em execução de 'Maestrini Dev'..." -ForegroundColor Yellow
        $running | Stop-Process -Force
        Start-Sleep -Milliseconds 600
    } else {
        Write-Warning "O processo 'Maestrini Dev' está em execução. Use -CloseRunning se houver bloqueio de arquivos."
    }
}

# 2. Rodar testes unitários
if (-not $SkipTests) {
    Write-Host "[2/6] Executando testes unitários (WindowsIntegration.Core)..." -ForegroundColor Cyan
    dotnet run --project "Tests\WindowsIntegration.Core\WindowsIntegration.Core.Tests.csproj"
    if ($LASTEXITCODE -ne 0) { throw "Falha nos testes unitários." }
} else {
    Write-Host "[2/6] Testes unitários ignorados (-SkipTests)." -ForegroundColor DarkGray
}

# 3. Publicar para win-x64 com verificação de layout do .csproj
$publishDir = Join-Path $root "publish"
if (Test-Path $publishDir) {
    Write-Host "[3/6] Limpando pasta publish anterior..." -ForegroundColor Cyan
    Remove-Item $publishDir -Recurse -Force
}

$selfContainedValue = if ($SelfContained) { "true" } else { "false" }
Write-Host "[3/6] Publicando Maestrini Dev (Release | win-x64 | SelfContained=$selfContainedValue)..." -ForegroundColor Cyan

dotnet publish "Maestrini Dev.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained $selfContainedValue `
    -o $publishDir `
    -p:VerifyWindowsPublish=true

if ($LASTEXITCODE -ne 0) { throw "Falha no dotnet publish." }

# 4. Validar artefatos de todas as IAs e módulos no publish
Write-Host "[4/6] Validando artefatos das IAs e módulos em publish\..." -ForegroundColor Cyan

$requiredFiles = @(
    "Maestrini Dev.exe",
    "Maestrini Dev.dll",
    "runtimes\win-x64\native\whisper.dll",
    "runtimes\win-x64\whisper.dll",
    "Tools\Formatter\format.mjs",
    "Tools\Formatter\node_modules\prettier\index.mjs",
    "Tools\MusicAudio\analyze_music.py",
    "Tools\MusicAudio\analyze_piano.py",
    "Tools\MusicAudio\separate_stems.py",
    "Tools\MusicAudio\separate_guitar_timbres.py",
    "Tools\MusicAudio\separate_guitar_banquet.py",
    "Tools\MusicAudio\track_beats.py",
    "Tools\MusicAudio\detect_onsets.py",
    "Tools\MusicAudio\measure_loudness.py",
    "Tools\MusicAudio\segment_tempo.py",
    "Tools\MusicAudio\segment_structure.py"
)

# Nota: o target ValidateWindowsPublishLayout já valida runtimes\win-x64\*.dll; checamos explicitamente aqui também
$missing = @()
foreach ($rel in $requiredFiles) {
    $full = Join-Path $publishDir $rel
    if (-not (Test-Path $full)) {
        # Alguns pacotes Whisper colocam em runtimes\win-x64\ ou runtimes\win-x64\native\
        if ($rel -like "runtimes\win-x64\*") { continue }
        $missing += $rel
    }
}

$whisperCore = @(
    "whisper.dll",
    "ggml-whisper.dll",
    "ggml-base-whisper.dll",
    "ggml-cpu-whisper.dll"
)
foreach ($dll in $whisperCore) {
    $inRootRuntime = Test-Path (Join-Path $publishDir "runtimes\win-x64\$dll")
    $inNativeRuntime = Test-Path (Join-Path $publishDir "runtimes\win-x64\native\$dll")
    if (-not ($inRootRuntime -or $inNativeRuntime)) {
        $missing += "runtimes\win-x64\$dll"
    }
}

$petManifests = Get-ChildItem -Path (Join-Path $publishDir "assets\Panda\colecao-metal-panda") -Filter "pet.json" -Recurse -ErrorAction SilentlyContinue
if (-not $petManifests) {
    $missing += "assets\Panda\colecao-metal-panda\**\pet.json"
}

if ($missing.Count -gt 0) {
    throw ("Artefatos obrigatórios ausentes em publish\:`n - " + ($missing -join "`n - "))
}

Write-Host "  OK: Whisper nativo, scripts Python (MusicAudio), Prettier e manifests do Pet validados." -ForegroundColor Green

# 5. Diagnóstico não-bloqueante do ambiente de IAs na máquina
Write-Host "[5/6] Verificando serviços externos de IA (Ollama / WSL)..." -ForegroundColor Cyan

$ollamaPort = if ($env:MAESTRINI_OLLAMA_PORT) { $env:MAESTRINI_OLLAMA_PORT } else { "11434" }
try {
    $resp = Invoke-WebRequest -Uri "http://127.0.0.1:$ollamaPort/api/tags" -UseBasicParsing -TimeoutSec 2
    Write-Host "  OK: Ollama respondendo em 127.0.0.1:$ollamaPort (HTTP $($resp.StatusCode))." -ForegroundColor Green
} catch {
    Write-Warning "Ollama não respondeu em 127.0.0.1:$ollamaPort. O chat Pet AI / Tutor musical precisará do Ollama ativo em execução."
}

$wslCmd = Get-Command wsl.exe -ErrorAction SilentlyContinue
if ($wslCmd) {
    Write-Host "  OK: wsl.exe encontrado ($($wslCmd.Source))." -ForegroundColor Green
} else {
    Write-Warning "wsl.exe não encontrado no PATH. As IAs musicais em Python/WSL e Piper TTS no WSL não estarão disponíveis sem WSL."
}

$whisperModelsDir = Join-Path $env:LOCALAPPDATA "MaestriniDev\PetAi\Models"
$ggmlModels = Get-ChildItem -Path $whisperModelsDir -Filter "*.bin" -ErrorAction SilentlyContinue
if ($ggmlModels) {
    Write-Host "  OK: $($ggmlModels.Count) modelo(s) Whisper local (.bin) encontrado(s) em $whisperModelsDir." -ForegroundColor Green
} else {
    Write-Warning "Nenhum modelo Whisper (.bin) encontrado em $whisperModelsDir. Baixe ou selecione um modelo no PetVoiceWindow ao usar transcrição offline."
}

# 6. Gerar o instalador via Inno Setup
if ($SkipInstaller) {
    Write-Host "[6/6] Geração do instalador ignorada (-SkipInstaller). Pasta publish\ pronta." -ForegroundColor Yellow
    exit 0
}

Write-Host "[6/6] Compilando instalador Inno Setup (installer.iss)..." -ForegroundColor Cyan

$isccCandidates = @(
    (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
) | Where-Object { $_ -and (Test-Path $_) }

$iscc = $isccCandidates | Select-Object -First 1
if (-not $iscc) {
    Write-Warning "Inno Setup 6 (ISCC.exe) não encontrado neste sistema."
    Write-Host "Instale o Inno Setup 6 executando:" -ForegroundColor Yellow
    Write-Host "  winget install JRSoftware.InnoSetup" -ForegroundColor White
    Write-Host "Depois rode novamente: .\Build-Installer.ps1" -ForegroundColor Yellow
    exit 1
}

& $iscc (Join-Path $root "installer.iss")
if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar installer.iss." }

$outputExe = Join-Path $root "installer_output\MaestriniDevSetup.exe"
if (-not (Test-Path $outputExe)) {
    throw "Compilação terminou, mas $outputExe não foi encontrado."
}

$sizeMb = [Math]::Round((Get-Item $outputExe).Length / 1MB, 2)
Write-Host "=== Concluído! Instalador gerado ($sizeMb MB): ===" -ForegroundColor Green
Write-Host $outputExe -ForegroundColor White

