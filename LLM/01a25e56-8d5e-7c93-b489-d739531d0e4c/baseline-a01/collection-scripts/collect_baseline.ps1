$ErrorActionPreference = 'Stop'
$output = Join-Path $PSScriptRoot 'baseline-a01'
$workspace = 'D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini Dev/Panda'
New-Item -ItemType Directory -Path $output -Force | Out-Null

function Save-Json([string]$Name, $Value) {
    $json = ConvertTo-Json -InputObject $Value -Depth 24
    [IO.File]::WriteAllText((Join-Path $output $Name), $json, [Text.UTF8Encoding]::new($false))
}

$started = [DateTimeOffset]::UtcNow.ToString('o')
$ollama = 'C:/Users/eriko/AppData/Local/Programs/Ollama/ollama.exe'
$hardware = [ordered]@{
    cpu = @(Get-CimInstance Win32_Processor | Select-Object Name,NumberOfCores,NumberOfLogicalProcessors)
    memory = Get-CimInstance Win32_ComputerSystem | Select-Object TotalPhysicalMemory
    gpu = @(Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion)
    windows = Get-CimInstance Win32_OperatingSystem | Select-Object Caption,Version,BuildNumber,FreePhysicalMemory
    cpu_only_experiment = $true
    discrepancy = 'Windows enumerates AMD Radeon RX 580 2048SP, although the user described a machine without a dedicated GPU. No compute support or physical presence test performed.'
}
Save-Json 'hardware.json' $hardware

$version = Invoke-RestMethod 'http://127.0.0.1:11434/api/version' -TimeoutSec 10
$tags = Invoke-RestMethod 'http://127.0.0.1:11434/api/tags' -TimeoutSec 10
$residentsBefore = Invoke-RestMethod 'http://127.0.0.1:11434/api/ps' -TimeoutSec 10
Save-Json 'ollama-version.json' $version
Save-Json 'ollama-tags.json' $tags
Save-Json 'ollama-residents-before.json' $residentsBefore
$cli = [ordered]@{ version = @(& $ollama --version); list = @(& $ollama list); ps = @(& $ollama ps) }
Save-Json 'ollama-cli.json' $cli
$shows = @()
foreach ($model in $tags.models) {
    $body = @{ model = $model.name } | ConvertTo-Json
    $show = Invoke-RestMethod 'http://127.0.0.1:11434/api/show' -Method Post -ContentType 'application/json' -Body $body -TimeoutSec 15
    $cliShow = @(& $ollama show $model.name)
    $shows += [ordered]@{
        tag = $model.name
        digest = $model.digest
        digest_source = 'Ollama API reported digest; blob contents not independently rehashed'
        parameters = $show.parameters
        model_info = $show.model_info
        details = $show.details
        capabilities = $show.capabilities
        cli_show = $cliShow
    }
}
Save-Json 'ollama-show.json' $shows
Save-Json 'ollama-residents-after.json' (Invoke-RestMethod 'http://127.0.0.1:11434/api/ps' -TimeoutSec 10)

$safeVariables = @('MAESTRINI_OLLAMA_MODEL','MAESTRINI_OLLAMA_PORT','MAESTRINI_OLLAMA_TIMEOUT_SECONDS',
    'MAESTRINI_WSL_DISTRO','MAESTRINI_WSL_USER','MAESTRINI_WHISPER_PYTHON','MAESTRINI_WHISPER_CACHE',
    'MAESTRINI_PIPER_PYTHON','MAESTRINI_PIPER_MODELS_WINDOWS','MAESTRINI_PIPER_MODELS_WSL',
    'OLLAMA_MODELS','OLLAMA_NUM_PARALLEL','OLLAMA_MAX_LOADED_MODELS')
$environment = [ordered]@{}
foreach ($name in $safeVariables) {
    $environment[$name] = [ordered]@{
        audit_process = [Environment]::GetEnvironmentVariable($name, 'Process')
        user = [Environment]::GetEnvironmentVariable($name, 'User')
        machine = [Environment]::GetEnvironmentVariable($name, 'Machine')
    }
}
Save-Json 'environment-selected.json' $environment

$configPath = 'C:/Users/eriko/AppData/Local/MaestriniDev/PetAi/pipeline-config.json'
$config = [ordered]@{ path = $configPath; exists = [IO.File]::Exists($configPath) }
if ($config.exists) {
    try {
        $parsed = Get-Content -Raw -LiteralPath $configPath | ConvertFrom-Json
        $config.sha256 = (Get-FileHash -LiteralPath $configPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $config.selected = [ordered]@{
            PrimaryModel = $parsed.PrimaryModel
            KeepAlive = $parsed.KeepAlive
            Proofreader = $parsed.Proofreader | Select-Object Enabled,AutoRunAfterTranscription,Model,Temperature,KeepAlive,Style
        }
    } catch { $config.error = $_.Exception.Message }
}
Save-Json 'application-settings.json' $config

$sources = @('Services/PetAi/WslWhisperService.cs','Services/PetAi/WhisperTranscriptionService.cs',
    'Services/PetAi/PetChatService.cs','Services/PetAi/PetChatConfiguration.cs',
    'Services/PetAi/PetWslConfiguration.cs','Services/PetAi/TranscriptProofreaderService.cs',
    'Services/PetAi/PetAiPipelineConfig.cs','Maestrini Dev.csproj','requirements-asr.txt')
$sources += @(Get-ChildItem -LiteralPath (Join-Path $workspace 'Tools/MusicAudio') -File -Filter '*.py' | ForEach-Object { 'Tools/MusicAudio/' + $_.Name })
$sourceHashes = @()
foreach ($relative in $sources) {
    $source = Join-Path $workspace $relative
    $destination = Join-Path (Join-Path $output 'source-snapshot') $relative
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath $source -Destination $destination
    $sourceHashes += [ordered]@{ source = $source; snapshot = $destination; sha256 = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant() }
}
Save-Json 'source-hashes.json' $sourceHashes
$manual = 'C:/Users/eriko/Downloads/Manual_Laboratorio_IA_Pet.pdf'
Save-Json 'manual-source.json' ([ordered]@{ path = $manual; sha256 = (Get-FileHash -LiteralPath $manual -Algorithm SHA256).Hash.ToLowerInvariant(); interpretation = 'Reference document. The current user message determines execution scope and sequence.' })

foreach ($name in @('wsl-python-inventory.jsonl','windows-python-inventory.jsonl','model-files.json')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $output $name)
}
Save-Json 'capture.json' ([ordered]@{
    started_utc = $started
    finished_utc = [DateTimeOffset]::UtcNow.ToString('o')
    timezone = 'America/Sao_Paulo'
    stage = 'Inventory preparation for A01. Audio experiment not executed.'
    git_head = (& git -C $workspace rev-parse HEAD)
    git_status = @(& git -C $workspace status --short)
    inference = [ordered]@{ performed = $false; load_seconds = $null; inference_seconds = $null; peak_ram_bytes = $null; reason = 'No frozen speech input and human literal reference selected yet.' }
})
Write-Output "Saved baseline inventory to $output"
