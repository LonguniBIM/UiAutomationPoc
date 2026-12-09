#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Destination = 'C:\Users\Public\Documents\RevitUiAutomationPoc\publish',
    [switch]$Deploy
)
$ErrorActionPreference = 'Stop'
$project = Join-Path (Split-Path $PSScriptRoot -Parent) 'RevitUiAutomationPoc.csproj'
if (-not (Test-Path -LiteralPath $project)) { throw "Project missing: $project" }
$sdks = @(& dotnet --list-sdks 2>$null)
if ($LASTEXITCODE -ne 0 -or -not ($sdks | Where-Object { $_ -match '^10\.' })) {
    throw 'Build requires .NET 10 SDK (x64). Install it from https://dotnet.microsoft.com/download/dotnet/10.0 before publishing.'
}
$stage = Join-Path ([IO.Path]::GetTempPath()) ('UIA-stage-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
Write-Host "Publishing into staging directory: $stage"
& dotnet publish $project --configuration Release --runtime win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true --output $stage
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed; existing deployment is untouched.' }
$exe = Join-Path $stage 'RevitUiAutomationPoc.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Expected executable not found: $exe" }
& $exe --help
if ($LASTEXITCODE -ne 0) { throw 'Published executable failed --help; existing deployment is untouched.' }
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash
Write-Host "STAGED_EXE=$exe"
Write-Host "STAGED_SHA256=$hash"
if (-not $Deploy) {
    Write-Host 'Validation complete. No deployment was performed. Add -Deploy for an interactive deployment.'
    return
}
$choice = Read-Host "Deploy executable to '$Destination'? Type DEPLOY to confirm"
if ($choice -cne 'DEPLOY') { Write-Host 'Cancelled; staged files remain available.'; return }
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$target = Join-Path $Destination 'RevitUiAutomationPoc.exe'
if (Test-Path -LiteralPath $target) {
    $backupDir = Join-Path (Split-Path $Destination -Parent) 'backups'
    New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
    $backupName = 'RevitUiAutomationPoc-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N') + '.exe'
    Copy-Item -LiteralPath $target -Destination (Join-Path $backupDir $backupName) -ErrorAction Stop
    Write-Host "Backup created: $backupName"
}
Copy-Item -LiteralPath $exe -Destination $target -Force -ErrorAction Stop
$deployedHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $target).Hash
if ($deployedHash -ne $hash) { throw 'Deployment checksum mismatch.' }
Write-Host "DEPLOYED=$target"
Write-Host "DEPLOYED_SHA256=$deployedHash"
