#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [switch]$CleanPublish,
    [switch]$CheckMusicEnvironment,
    [ValidateSet('direct', 'hpss')]
    [string]$MusicMode = 'direct',
    [string]$MusicCheckpoint,
    [string]$MusicEnvironmentJson
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$isWindowsHost = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT

$projects = @(
    'Clipboard.Core/Clipboard.Core.Tests.csproj'
    'TaskNotes.Core/TaskNotes.Core.Tests.csproj'
    'ImageEditor.Core/ImageEditor.Core.Tests.csproj'
    'PandaAi.Core/PandaAi.Core.Tests.csproj'
    'MusicTutor.Core/MusicTutor.Core.Tests.csproj'
    'MusicRhythm.Core/MusicRhythm.Core.Tests.csproj'
    'HttpFlow.Core/HttpFlow.Core.Tests.csproj'
    'Olho.Core/Olho.Core.Tests.csproj'
)

$typographyProject = 'Tipografia/Tipografia.Tests.csproj'
if (Test-Path -LiteralPath (Join-Path $PSScriptRoot $typographyProject) -PathType Leaf) {
    $projects += $typographyProject
} else {
    Write-Host "SKIP: $typographyProject (ausente neste checkout)"
}

$networkValidationProject = 'NetworkCapture/NetworkCapture.csproj'
if ($isWindowsHost) {
    $projects += @(
        'TaskNotes/TaskNotes.Tests.csproj'
        'ImageEditor/ImageEditor.Tests.csproj'
        'Karaoke.Windows/Karaoke.Windows.Tests.csproj'
        'Olho/Olho.Tests.csproj'
        $networkValidationProject
    )
}

$results = [ordered]@{}
$validationExitCode = 0
foreach ($project in $projects) {
    $projectPath = Join-Path $PSScriptRoot $project
    Write-Host "==> $project ($Configuration)"
    $projectArgs = @()
    if ($project -eq $networkValidationProject) {
        $projectArgs = @('--', '--validate-local')
    }
    $checks = 0
    $reportedChecks = $null
    & dotnet run --project $projectPath --configuration $Configuration @projectArgs | ForEach-Object {
        $line = [string]$_
        Write-Host $line
        if ($line -match '^PASS: ([0-9]+) checks(?: completed successfully\.|\. Artifacts:)') {
            $reportedChecks = [int]$Matches[1]
        } elseif ($line -match '^(PASS|OK): ') {
            $checks++
        }
    }
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        Write-Host "FAIL: $project (exit $exitCode)"
        $validationExitCode = $exitCode
        $results[$project] = @{ Checks = $checks; Complete = $false }
        break
    }
    if ($null -ne $reportedChecks) { $checks = $reportedChecks }
    if ($checks -eq 0) {
        Write-Host "FAIL: $project (zero testes executados)"
        $validationExitCode = 1
        $results[$project] = @{ Checks = $checks; Complete = $false }
        break
    }
    $results[$project] = @{ Checks = $checks; Complete = $true }
}

$musicResult = $null
if ($CheckMusicEnvironment -and $validationExitCode -eq 0) {
    $musicProjectPath = Join-Path $PSScriptRoot 'MusicRhythm.Core/MusicRhythm.Core.Tests.csproj'
    $musicArgs = @('--', '--check-environment', $MusicMode)
    if ($MusicCheckpoint) { $musicArgs += @('--checkpoint', $MusicCheckpoint) }
    if ($MusicEnvironmentJson) { $musicArgs += @('--json', $MusicEnvironmentJson) }
    Write-Host '==> Ambiente de ritmo'
    $musicChecks = 0
    & dotnet run --project $musicProjectPath --configuration $Configuration @musicArgs | ForEach-Object {
        $line = [string]$_
        Write-Host $line
        if ($line -match '^PASS: ') { $musicChecks++ }
    }
    $exitCode = $LASTEXITCODE
    $musicResult = @{ Checks = $musicChecks; Complete = ($exitCode -eq 0) }
    if ($exitCode -ne 0) {
        Write-Host "FAIL: ambiente de ritmo (exit $exitCode)"
        $validationExitCode = $exitCode
    }
}

if ($CleanPublish -and $validationExitCode -eq 0) {
    $workspace = Split-Path -Parent $PSScriptRoot
    $publishRun = Join-Path ([IO.Path]::GetTempPath()) ("MaestriniDev-validation-" + [Guid]::NewGuid().ToString("N"))
    $publishPath = Join-Path $publishRun 'publish'
    $artifactsPath = Join-Path $publishRun 'build'
    $appProject = Join-Path $workspace 'Maestrini Dev.csproj'
    Write-Host "==> Publicação limpa Windows x64 ($Configuration)"
    & dotnet publish $appProject --configuration $Configuration --runtime win-x64 --self-contained false --artifacts-path $artifactsPath --output $publishPath -p:EnableWindowsTargeting=true -p:VerifyWindowsPublish=true
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        Write-Host "FAIL: publicação Windows x64 (exit $exitCode)"
        $validationExitCode = $exitCode
    } else {
        $publishedFfmpeg = Join-Path $publishPath 'Tools/FFmpeg/ffmpeg.exe'
        try {
            if (-not (Test-Path -LiteralPath $publishedFfmpeg -PathType Leaf)) { throw 'FFmpeg ausente.' }
            & $publishedFfmpeg -version | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "FFmpeg saiu com código $LASTEXITCODE." }
            Write-Host "PASS: publicação Windows x64 em $publishPath"
        } catch {
            Write-Host "FAIL: FFmpeg publicado. Materialize o arquivo Git LFS. $($_.Exception.Message)"
            $validationExitCode = 1
        }
    }
}

if ($validationExitCode -eq 0) {
    Write-Host "PASS: $($projects.Count) projetos verificados."
    if (-not $isWindowsHost) {
        Write-Host 'Etapa WPF pendente. Rode este script no Windows.'
    }
}

Write-Host ''
Write-Host 'Testes aprovados por projeto'
$totalChecks = 0
foreach ($project in $projects) {
    $result = $results[$project]
    if ($null -eq $result) {
        Write-Host ("  {0}  não executado" -f $project)
        continue
    }
    $totalChecks += $result.Checks
    $status = if ($result.Complete) { '' } else { ' (execução interrompida)' }
    Write-Host ("  {0}  {1}{2}" -f $project, $result.Checks, $status)
}
if ($CheckMusicEnvironment) {
    if ($null -eq $musicResult) {
        Write-Host '  Ambiente de ritmo  não executado'
    } else {
        $totalChecks += $musicResult.Checks
        $status = if ($musicResult.Complete) { '' } else { ' (com falhas)' }
        Write-Host ("  Ambiente de ritmo  {0}{1}" -f $musicResult.Checks, $status)
    }
}
Write-Host ("Total de testes aprovados  {0}" -f $totalChecks)
if ($validationExitCode -ne 0) { exit $validationExitCode }
