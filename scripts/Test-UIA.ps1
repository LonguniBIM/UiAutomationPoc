#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Executable = 'C:\Users\Public\Documents\RevitUiAutomationPoc\publish\RevitUiAutomationPoc.exe',
    [int]$ProcessId = 0,
    [int]$Depth = 3
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Executable)) { throw "Executable not found: $Executable" }
Write-Host "Machine=$env:COMPUTERNAME"
Write-Host "User=$env:USERNAME"
Write-Host "Executable=$Executable"
Write-Host "SHA256=$((Get-FileHash -Algorithm SHA256 -LiteralPath $Executable).Hash)"
& $Executable --help
if ($LASTEXITCODE -ne 0) { throw "Help command failed (exit $LASTEXITCODE)" }
Write-Host 'CHECK_HELP=PASS'
if ($ProcessId -le 0) {
    Write-Host 'CHECK_UIA=NOT_RUN. Supply -ProcessId for an explicitly authorized target app.'
    Write-Host 'Example: .\scripts\Test-UIA.ps1 -ProcessId <CalculatorPID>'
    return
}
# Windows Calculator can use ApplicationFrameHost rather than CalculatorApp as its window PID.
# Verify the UIA window identity before running the inspection.
$listJson = & $Executable list --filter Calculator
if ($LASTEXITCODE -ne 0) { throw 'UIA window listing failed.' }
$listResult = ($listJson -join [Environment]::NewLine) | ConvertFrom-Json
$authorized = @($listResult.windows | Where-Object {
    $_.ProcessId -eq $ProcessId -and $_.Name -eq 'Calculator'
})
if ($authorized.Count -ne 1) {
    throw "Refusing inspection: PID $ProcessId must identify exactly one UIA top-level window named Calculator."
}
$json = & $Executable inspect --pid $ProcessId --depth $Depth
if ($LASTEXITCODE -ne 0) { throw "Inspect failed: $($json -join [Environment]::NewLine)" }
$result = ($json -join [Environment]::NewLine) | ConvertFrom-Json
if (-not $result.success -or $result.elementCount -le 0) {
    throw "UIA inspection returned no valid elements: $($json -join [Environment]::NewLine)"
}
Write-Host "CHECK_UIA=PASS PID=$ProcessId ELEMENTS=$($result.elementCount)"
Write-Output $json
