[CmdletBinding()]
param(
    [switch]$SelfContained,
    [switch]$ClassicInno,
    [switch]$CloseRunning,
    [switch]$SkipTests,
    [switch]$SkipInstaller,
    [switch]$SkipSign,
    [switch]$Laboratory,
    [string]$CertThumbprint = "FEA0BA91240C642FD1372E295B28B9D52884CED7",
    [string]$OutputRoot,
    [string]$VCRedistPath
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root
$buildRoot = if ($OutputRoot) { (New-Item -ItemType Directory -Path $OutputRoot).FullName } else { $root }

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

    $signArgs = @('sign', '/sha1', $CertThumbprint, '/fd', 'SHA256')
    if (-not $Laboratory) {
        $signArgs += @('/tr', 'http://timestamp.digicert.com', '/td', 'SHA256')
    }
    & $signtool @signArgs $TargetPath | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Falha ao assinar '$TargetPath' no modo $verificationMode."
    }

    $hash = (Get-FileHash -LiteralPath $TargetPath -Algorithm SHA256).Hash
    & dotnet $verifier $TargetPath $hash $expectedSignerSha256 $verificationMode | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Falha na verificação Authenticode de '$TargetPath'." }
    return $hash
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

if ($SkipSign -and -not $SkipInstaller) {
    throw "-SkipSign só pode ser usado com -SkipInstaller. O instalador e o motor exigem assinatura verificável."
}

if (-not $SkipSign) {
    if ($Laboratory -and -not $PSBoundParameters.ContainsKey('CertThumbprint')) {
        throw "Use -Laboratory com -CertThumbprint para selecionar explicitamente o certificado de teste."
    }
    if ($CertThumbprint -notmatch '^[0-9A-Fa-f]{40}$') {
        throw "-CertThumbprint deve identificar um certificado de assinatura em Cert:\CurrentUser\My."
    }
    $signtool = Find-SignTool
    if (-not $signtool) { throw "signtool.exe do Windows SDK é necessário para assinar o pacote." }

    $certificatePath = "Cert:\CurrentUser\My\$CertThumbprint"
    $certificate = Get-Item -LiteralPath $certificatePath -ErrorAction SilentlyContinue
    if (-not $certificate -or -not $certificate.HasPrivateKey) {
        throw "Certificado de assinatura com chave privada não encontrado em $certificatePath."
    }
    $digest = [System.Security.Cryptography.SHA256]::Create()
    try { $expectedSignerSha256 = [BitConverter]::ToString($digest.ComputeHash($certificate.RawData)).Replace('-', '') }
    finally { $digest.Dispose() }

    $verificationMode = if ($Laboratory) { 'laboratory' } else { 'release' }
    $verifierDirectory = Join-Path $root 'artifacts\setup-verification'
    dotnet build 'installer\Maestrini.Setup.Verify\Maestrini.Setup.Verify.csproj' -c Release -o $verifierDirectory
    if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar o verificador Authenticode." }
    $verifier = Join-Path $verifierDirectory 'Maestrini.Setup.Verify.dll'
}

$iscc = if (-not $SkipInstaller) { Find-Iscc }
if (-not $SkipInstaller -and -not $iscc) {
    throw "Inno Setup não encontrado. O compilador ISCC.exe é necessário para gerar o instalador."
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
$publishDir = Join-Path $buildRoot "publish"
if (Test-Path $publishDir) {
    Write-Host "[3/7] Limpando pasta publish anterior..." -ForegroundColor Cyan
    $publishItem = Get-Item -LiteralPath $publishDir
    if ($publishItem.Attributes -band [IO.FileAttributes]::ReparsePoint -or
        (Split-Path -Parent $publishItem.FullName) -ne $buildRoot) {
        throw "A pasta publish não está diretamente sob a raiz de build."
    }
    Remove-Item -LiteralPath $publishItem.FullName -Recurse -Force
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

$modelDir = Join-Path $publishDir 'assets\Modelos\Olho'
$models = Get-Content -LiteralPath (Join-Path $modelDir 'manifesto.json') -Raw | ConvertFrom-Json
foreach ($model in @($models.palma, $models.mao)) {
    $file = Get-Item -LiteralPath (Join-Path $modelDir $model.arquivo)
    $license = Get-Item -LiteralPath (Join-Path $modelDir $model.arquivoLicenca)
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    if ($file.Length -ne $model.bytes -or $hash -ne $model.sha256 -or $license.Length -eq 0) {
        throw "Artefatos do Olho divergentes do manifesto ($($model.arquivo))."
    }
    Write-Host "  Olho: $($model.arquivo), SHA-256 $hash, licença $($model.licenca)"
}

$null = Invoke-CodeSign -TargetPath (Join-Path $publishDir "Maestrini Dev.exe")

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

$outDir = Join-Path $buildRoot "installer_output"
$stage = Join-Path $outDir ('.build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
$finalExePath = Join-Path $outDir 'MaestriniDevSetup.exe'
$innoScript = Join-Path $root 'installer.iss'
try {
    $redist = Join-Path $stage 'vc_redist.x64.exe'
    if ($VCRedistPath) {
        Copy-Item -LiteralPath $VCRedistPath -Destination $redist
    } else {
        Invoke-WebRequest -Uri 'https://aka.ms/vc14/vc_redist.x64.exe' -UseBasicParsing -OutFile $redist -TimeoutSec 120
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $redist
    $redistInfo = (Get-Item -LiteralPath $redist).VersionInfo
    if ($signature.Status -ne 'Valid' -or
        $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false) -ne 'Microsoft Corporation' -or
        $redistInfo.ProductName -notmatch 'Visual C\+\+.+Redistributable \(x64\)') {
        throw 'O redistribuível Visual C++ x64 não passou na verificação de assinatura e produto.'
    }
    $redistHash = (Get-FileHash -LiteralPath $redist -Algorithm SHA256).Hash
    Write-Host "  Visual C++ x64 offline: $($redistInfo.ProductVersion), SHA-256 $redistHash"
    if ($ClassicInno) {
        Write-Host "[6/7] Compilando instalador clássico Inno (installer.iss)..." -ForegroundColor Cyan
        & $iscc "-o$stage" "/DPublishSource=$publishDir" "/DVCRedistSource=$redist" $innoScript
        if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar installer.iss." }
        $candidate = Join-Path $stage 'MaestriniDevSetup.exe'
    } else {
        Write-Host "[6/7] Compilando motor Inno silencioso (Maestrini.Engine.exe)..." -ForegroundColor Cyan
        & $iscc "-o$stage" "/DPublishSource=$publishDir" "/DVCRedistSource=$redist" '/DEngineOutputName=Maestrini.Engine' $innoScript
        if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar Maestrini.Engine.exe." }

        $engineExe = Join-Path $stage 'Maestrini.Engine.exe'
        $engineSha256 = Invoke-CodeSign -TargetPath $engineExe
        $manifest = [ordered]@{
            productVersion = "1.0.0"
            engineSha256 = $engineSha256
            expectedSignerSha256 = $expectedSignerSha256
            laboratoryOffline = $Laboratory.IsPresent
            builtUtc = (Get-Date).ToUniversalTime().ToString("o")
        }
        $json = $manifest | ConvertTo-Json
        [IO.File]::WriteAllText((Join-Path $stage 'engine-manifest.json'), $json, [Text.UTF8Encoding]::new($false))

        Write-Host "[7/7] Publicando Bootstrapper WPF Universal (MaestriniDevSetup.exe)..." -ForegroundColor Cyan
        $bootstrapperPublish = Join-Path $stage 'bootstrapper'
        dotnet publish "installer\Maestrini.Setup\Maestrini.Setup.csproj" `
            -c Release `
            -r win-x64 `
            --self-contained true `
            -p:PublishSingleFile=true `
            -p:PublishTrimmed=false `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:RequireEmbeddedEngine=true `
            "-p:SetupEmbeddedDirectory=$stage" `
            -o $bootstrapperPublish

        if ($LASTEXITCODE -ne 0) { throw "Falha ao publicar Maestrini.Setup.csproj." }
        $candidate = Join-Path $bootstrapperPublish 'MaestriniDevSetup.exe'
    }

    $finalHash = Invoke-CodeSign -TargetPath $candidate
    Move-Item -LiteralPath $candidate -Destination $finalExePath -Force
    if (-not $ClassicInno) {
        Move-Item -LiteralPath $engineExe -Destination (Join-Path $outDir 'Maestrini.Engine.exe') -Force
    }
} finally {
    $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
    if ((Split-Path -Parent $resolvedStage) -eq (Resolve-Path -LiteralPath $outDir).Path) {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}

$sizeMb = [Math]::Round((Get-Item $finalExePath).Length / 1MB, 2)

Write-Host "=== Instalador assinado e verificado ($verificationMode) ===" -ForegroundColor Green
Write-Host "Arquivo : $finalExePath" -ForegroundColor White
Write-Host "Tamanho : $sizeMb MB" -ForegroundColor White
Write-Host "SHA-256 : $finalHash" -ForegroundColor White
