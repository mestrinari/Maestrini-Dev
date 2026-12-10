#Requires -Version 5.1
param([ValidateSet('default', 'success', 'failure', 'suite-failure', 'empty-suite', 'zero-summary')][string]$Scenario)

$ErrorActionPreference = 'Stop'
$scriptPath = Join-Path $PSScriptRoot 'Run-Validation.ps1'
if ($Scenario) {
    function dotnet {
        $global:LASTEXITCODE = 0
        if ($args -contains '--check-environment') {
            if ($args -notcontains 'hpss' -or $args -notcontains 'model with spaces.ckpt' -or
                $args -notcontains 'report with spaces.json') {
                throw 'Music arguments were not forwarded individually.'
            }
            'PASS: FFmpeg'
            if ($Scenario -eq 'failure') {
                'FAIL: MSAF'
                $global:LASTEXITCODE = 1
            } else {
                'PASS: MSAF'
            }
        } elseif ($Scenario -eq 'suite-failure') {
            $global:LASTEXITCODE = 2
        } elseif ($Scenario -eq 'empty-suite') {
            'Suite process finished.'
        } elseif ($Scenario -eq 'zero-summary') {
            'PASS: 0 checks completed successfully.'
        } elseif ((Split-Path -Leaf $args[2]) -eq 'Clipboard.Core.Tests.csproj') {
            'PASS: suite check'
            'PASS: 3 checks completed successfully.'
        } elseif ((Split-Path -Leaf $args[2]) -eq 'TaskNotes.Core.Tests.csproj') {
            'OK: suite check'
            'PASS: 4 checks. Artifacts: simulated'
        } else {
            'PASS: suite check'
            'OK: another suite check'
        }
    }
    $validationArgs = @{}
    if ($Scenario -ne 'default') {
        $validationArgs = @{
            CheckMusicEnvironment = $true
            MusicMode = 'hpss'
            MusicCheckpoint = 'model with spaces.ckpt'
            MusicEnvironmentJson = 'report with spaces.json'
        }
    }
    & $scriptPath @validationArgs
    exit $LASTEXITCODE
}

function Invoke-Scenario([string]$Name) {
    $engine = (Get-Process -Id $PID).Path
    $lines = @(& $engine -NoProfile -File $PSCommandPath -Scenario $Name)
    $code = $LASTEXITCODE
    if ($lines[-1] -notmatch '^Total de testes aprovados  ([0-9]+)$') {
        throw "Missing final total for $Name."
    }
    @{ ExitCode = $code; Total = [int]$Matches[1]; Lines = $lines }
}

$default = Invoke-Scenario 'default'
if ($default.ExitCode -ne 0 -or $default.Total -lt 1 -or $default.Lines -match 'Ambiente de ritmo') {
    throw 'The standard run should omit environment probes.'
}
Write-Host 'PASS: default run skips environment probes'

if (-not ($default.Lines -match '^  Clipboard\.Core/Clipboard\.Core\.Tests\.csproj  3$') -or
    -not ($default.Lines -match '^  TaskNotes\.Core/TaskNotes\.Core\.Tests\.csproj  4$') -or
    -not ($default.Lines -match '^  ImageEditor\.Core/ImageEditor\.Core\.Tests\.csproj  2$')) {
    throw 'The runner should use both supported summaries and count individual PASS and OK lines.'
}
Write-Host 'PASS: both summary formats and individual PASS and OK lines are counted'

$success = Invoke-Scenario 'success'
if ($success.ExitCode -ne 0 -or $success.Total -ne ($default.Total + 2) -or
    -not ($success.Lines -match '^  Ambiente de ritmo  2$')) {
    throw 'Successful probes should add their checks to the final total once.'
}
Write-Host 'PASS: optional run forwards arguments and includes both approvals'

$failure = Invoke-Scenario 'failure'
if ($failure.ExitCode -ne 1 -or $failure.Total -ne ($default.Total + 1) -or
    -not ($failure.Lines -match '^  Ambiente de ritmo  1 \(com falhas\)$')) {
    throw 'A probe failure should preserve all approvals and return its exit code.'
}
Write-Host 'PASS: a failed probe keeps approvals and propagates failure'

$early = Invoke-Scenario 'suite-failure'
if ($early.ExitCode -ne 2 -or $early.Total -ne 0 -or $early.Lines -match '^==> Ambiente de ritmo') {
    throw 'A failed suite should skip optional probes and preserve its error.'
}
Write-Host 'PASS: a failed suite skips optional probes'

foreach ($name in @('empty-suite', 'zero-summary')) {
    $empty = Invoke-Scenario $name
    if ($empty.ExitCode -ne 1 -or $empty.Total -ne 0 -or
        -not ($empty.Lines -match '^FAIL: Clipboard\.Core/Clipboard\.Core\.Tests\.csproj \(zero testes executados\)$') -or
        $empty.Lines -match '^(==> Ambiente de ritmo|PASS: [0-9]+ projetos verificados\.)') {
        throw "A successful process with zero checks should fail and identify the project ($name)."
    }
    Write-Host "PASS: zero checks fail validation and identify the project ($name)"
}
Write-Host 'Total de testes aprovados  7'
