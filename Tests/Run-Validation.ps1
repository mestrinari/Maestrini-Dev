#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$isWindowsHost = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT

$projects = @(
    'Clipboard.Core/Clipboard.Core.Tests.csproj'
    'TaskNotes.Core/TaskNotes.Core.Tests.csproj'
    'ImageEditor.Core/ImageEditor.Core.Tests.csproj'
    'PandaAi.Core/PandaAi.Core.Tests.csproj'
    'HttpFlow.Core/HttpFlow.Core.Tests.csproj'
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
        $networkValidationProject
    )
}

foreach ($project in $projects) {
    $projectPath = Join-Path $PSScriptRoot $project
    Write-Host "==> $project ($Configuration)"
    $projectArgs = @()
    if ($project -eq $networkValidationProject) {
        $projectArgs = @('--', '--validate-local')
    }
    & dotnet run --project $projectPath --configuration $Configuration @projectArgs
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        Write-Host "FAIL: $project (exit $exitCode)"
        exit $exitCode
    }
}

Write-Host "PASS: $($projects.Count) projetos verificados."
if (-not $isWindowsHost) {
    Write-Host 'Etapa WPF pendente. Rode este script no Windows.'
}
