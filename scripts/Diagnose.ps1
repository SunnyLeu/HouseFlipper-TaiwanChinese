# Capture an existing installation and its original BepInEx log to an external directory.
param([string]$GameRoot=$env:HF1TW_GAME_ROOT,[string]$EvidenceDirectory)
. (Join-Path $PSScriptRoot 'Diagnostics.ps1')
try {
    if(-not $GameRoot){throw 'An explicit game installation is required'}
    $result=Get-ExternalDiagnosis $GameRoot $EvidenceDirectory
    $result|ConvertTo-Json -Depth 12
    if(@($result.files|Where-Object status -ceq 'Missing').Count){exit 2}
} catch {Write-HfFailure $_ 'Diagnose';exit 1}
