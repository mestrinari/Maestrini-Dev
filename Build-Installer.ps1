[CmdletBinding()]
param(
    [switch]$SelfContained,
    [switch]$ClassicInno,
    [switch]$CloseRunning,
    [switch]$SkipTests,
    [switch]$SkipInstaller,
    [switch]$SkipSign,
    [string]$CertThumbprint = "FEA0BA91240C642FD1372E295B28B9D52884CED7"
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

function Find-SignTool {
    $fromPath = Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue
    if ($fromPath -and (Test-Path $fromPath)) { return $fromPath }

    $kits = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Filter "signtool.exe" -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -like "*\x64\signtool.exe" } |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
    return $kits
}

function Invoke-CodeSign {
    param([string]$TargetPath)
    if ($SkipSign) {
        Write-Host "  Assinatura ignorada (-SkipSign): $TargetPath" -ForegroundColor DarkGray
        return
    }

    $signtool = Find-SignTool
    if (-not $signtool) {
        Write-Warning "signtool.exe não encontrado; pulando assinatura de $TargetPath."
        return
    }

    & $signtool sign /sha1 $CertThumbprint /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $TargetPath 2>$null
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "Timestamp online indisponível; assinando offline sem timestamp: $TargetPath"
        & $signtool sign /sha1 $CertThumbprint /fd SHA256 $TargetPath
        if ($LASTEXITCODE -ne 0) {
            throw "Falha ao assinar '$TargetPath' com certificado $CertThumbprint."
        }
    }
    Write-Host "  Assinado: $(Split-Path -Leaf $TargetPath)" -ForegroundColor Green
}

function Find-Iscc {
    $candidates = @(
        (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
    ) | Where-Object { $_ -and (Test-Path $_) }
    return ($candidates | Select-Object -First 1)
}

Write-Host "=== Maestrini Dev — Pipeline Oficial de Build e Instalador ===" -ForegroundColor Cyan

# 1. Processo em execução
$running = Get-Process -Name "Maestrini Dev" -ErrorAction SilentlyContinue
if ($running) {
    if ($CloseRunning) {
        Write-Host "[1/7] Solicitando o fechamento do Maestrini Dev..." -ForegroundColor Yellow
        $shutdownWait = [System.Diagnostics.Stopwatch]::StartNew()
        foreach ($process in $running) {
            try {
                if ($process.CloseMainWindow()) {
                    $remainingMs = [Math]::Max(0, 3000 - [int]$shutdownWait.ElapsedMilliseconds)
                    [void]$process.WaitForExit($remainingMs)
                }
            } catch [System.InvalidOperationException], [System.ComponentModel.Win32Exception] {
                # The process may already have exited or declined the request.
            }
        }
        if (Get-Process -Name "Maestrini Dev" -ErrorAction SilentlyContinue) {
            throw "O Maestrini Dev continua aberto. Conclua o trabalho pendente, feche o aplicativo e execute o build novamente."
        }
    } else {
        Write-Warning "O Maestrini Dev está em execução. Se houver bloqueio, feche o aplicativo ou use -CloseRunning para solicitar o fechamento."
    }
}

# 2. Testes unitários
if (-not $SkipTests) {
    Write-Host "[2/7] Executando testes unitários (WindowsIntegration + Setup.Core)..." -ForegroundColor Cyan
    dotnet run --project "Tests\WindowsIntegration.Core\WindowsIntegration.Core.Tests.csproj"
    if ($LASTEXITCODE -ne 0) { throw "Falha nos testes de WindowsIntegration.Core." }

    dotnet run --project "installer\Maestrini.Setup.Core.Tests\Maestrini.Setup.Core.Tests.csproj"
    if ($LASTEXITCODE -ne 0) { throw "Falha nos testes de Maestrini.Setup.Core." }
} else {
    Write-Host "[2/7] Testes unitários ignorados (-SkipTests)." -ForegroundColor DarkGray
}

# 3. Publicar aplicativo principal para win-x64
$publishDir = Join-Path $root "publish"
if (Test-Path $publishDir) {
    Write-Host "[3/7] Limpando pasta publish anterior..." -ForegroundColor Cyan
    Remove-Item $publishDir -Recurse -Force
}

$selfContainedApp = if ($SelfContained -or -not $ClassicInno) { "true" } else { "false" }
Write-Host "[3/7] Publicando Maestrini Dev (Release | win-x64 | SelfContained=$selfContainedApp)..." -ForegroundColor Cyan

dotnet publish "Maestrini Dev.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained $selfContainedApp `
    -o $publishDir `
    -p:VerifyWindowsPublish=true

if ($LASTEXITCODE -ne 0) { throw "Falha no dotnet publish do aplicativo." }

# 4. Validar artefatos de todas as IAs e módulos no publish
Write-Host "[4/7] Validando artefatos das IAs e módulos em publish\..." -ForegroundColor Cyan

$requiredFiles = @(
    "Maestrini Dev.exe",
    "Maestrini Dev.dll",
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

$missing = @()
foreach ($rel in $requiredFiles) {
    if (-not (Test-Path (Join-Path $publishDir $rel))) { $missing += $rel }
}

foreach ($dll in @("whisper.dll", "ggml-whisper.dll", "ggml-base-whisper.dll", "ggml-cpu-whisper.dll")) {
    $inRoot = Test-Path (Join-Path $publishDir "runtimes\win-x64\$dll")
    $inNative = Test-Path (Join-Path $publishDir "runtimes\win-x64\native\$dll")
    if (-not ($inRoot -or $inNative)) { $missing += "runtimes\win-x64\$dll" }
}

$petManifests = Get-ChildItem -Path (Join-Path $publishDir "assets\Panda\colecao-metal-panda") -Filter "pet.json" -Recurse -ErrorAction SilentlyContinue
if (-not $petManifests) { $missing += "assets\Panda\colecao-metal-panda\**\pet.json" }

if ($missing.Count -gt 0) {
    throw ("Artefatos obrigatórios ausentes em publish\:`n - " + ($missing -join "`n - "))
}

Invoke-CodeSign -TargetPath (Join-Path $publishDir "Maestrini Dev.exe")

# 5. Diagnóstico não-bloqueante de serviços externos (Ollama / WSL)
Write-Host "[5/7] Verificando serviços externos de IA (Ollama / WSL)..." -ForegroundColor Cyan
$ollamaPort = if ($env:MAESTRINI_OLLAMA_PORT) { $env:MAESTRINI_OLLAMA_PORT } else { "11434" }
try {
    $resp = Invoke-WebRequest -Uri "http://127.0.0.1:$ollamaPort/api/tags" -UseBasicParsing -TimeoutSec 2
    Write-Host "  OK: Ollama respondendo em 127.0.0.1:$ollamaPort (HTTP $($resp.StatusCode))." -ForegroundColor Green
} catch {
    Write-Warning "Ollama offline em 127.0.0.1:$ollamaPort (será iniciado automaticamente pelo app quando usado)."
}
if (Get-Command wsl.exe -ErrorAction SilentlyContinue) {
    Write-Host "  OK: wsl.exe disponível." -ForegroundColor Green
} else {
    Write-Warning "wsl.exe não encontrado no PATH."
}

if ($SkipInstaller) {
    Write-Host "[6/7] Geração do instalador ignorada (-SkipInstaller)." -ForegroundColor Yellow
    exit 0
}

$iscc = Find-Iscc
if (-not $iscc) {
    Write-Warning "Inno Setup 6 (ISCC.exe) não encontrado. Instale com: winget install JRSoftware.InnoSetup"
    exit 1
}

$outDir = Join-Path $root "installer_output"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

if ($ClassicInno) {
    Write-Host "[6/7] Compilando instalador clássico Inno (installer.iss)..." -ForegroundColor Cyan
    & $iscc (Join-Path $root "installer.iss")
    if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar installer.iss." }

    $finalExe = Join-Path $outDir "MaestriniDevSetup.exe"
    Invoke-CodeSign -TargetPath $finalExe
} else {
    Write-Host "[6/7] Compilando motor Inno silencioso (Maestrini.Engine.exe)..." -ForegroundColor Cyan
    & $iscc "/DEngineOutputName=Maestrini.Engine" (Join-Path $root "installer.iss")
    if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar Maestrini.Engine.exe." }

    $engineExe = Join-Path $outDir "Maestrini.Engine.exe"
    Invoke-CodeSign -TargetPath $engineExe

    $engineSha256 = (Get-FileHash $engineExe -Algorithm SHA256).Hash
    $embeddedDir = Join-Path $root "installer\Maestrini.Setup\Embedded"
    New-Item -ItemType Directory -Path $embeddedDir -Force | Out-Null

    try {
        Copy-Item $engineExe (Join-Path $embeddedDir "Maestrini.Engine.exe") -Force
        $manifest = [ordered]@{
            productVersion = "1.0.0"
            engineSha256 = $engineSha256
            expectedThumbprint = $CertThumbprint
            expectedSubject = "CN=Maestrini Dev"
            builtUtc = (Get-Date).ToUniversalTime().ToString("o")
        }
        $manifest | ConvertTo-Json | Set-Content (Join-Path $embeddedDir "engine-manifest.json") -Encoding UTF8

        Write-Host "[7/7] Publicando Bootstrapper WPF Universal (MaestriniDevSetup.exe)..." -ForegroundColor Cyan
        $bootstrapperPublish = Join-Path $root "artifacts\bootstrapper\win-x64"
        if (Test-Path $bootstrapperPublish) { Remove-Item $bootstrapperPublish -Recurse -Force }

        dotnet publish "installer\Maestrini.Setup\Maestrini.Setup.csproj" `
            -c Release `
            -r win-x64 `
            --self-contained true `
            -p:PublishSingleFile=true `
            -p:PublishTrimmed=false `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -o $bootstrapperPublish

        if ($LASTEXITCODE -ne 0) { throw "Falha ao publicar Maestrini.Setup.csproj." }

        $finalExe = Join-Path $outDir "MaestriniDevSetup.exe"
        Copy-Item (Join-Path $bootstrapperPublish "MaestriniDevSetup.exe") $finalExe -Force
        Invoke-CodeSign -TargetPath $finalExe
    }
    finally {
        if (Test-Path $embeddedDir) { Remove-Item $embeddedDir -Recurse -Force }
    }
}

$finalExePath = Join-Path $outDir "MaestriniDevSetup.exe"
$sizeMb = [Math]::Round((Get-Item $finalExePath).Length / 1MB, 2)
$finalHash = (Get-FileHash $finalExePath -Algorithm SHA256).Hash

Write-Host "=== Concluído! Instalador gerado e assinado ===" -ForegroundColor Green
Write-Host "Arquivo : $finalExePath" -ForegroundColor White
Write-Host "Tamanho : $sizeMb MB" -ForegroundColor White
Write-Host "SHA-256 : $finalHash" -ForegroundColor White
