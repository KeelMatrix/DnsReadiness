#requires -Version 7.4
param([switch]$WithoutIcon)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:KEELMATRIX_NO_TELEMETRY = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$root = (Resolve-Path "$PSScriptRoot/..").Path
Push-Location $root
try {
    . "$PSScriptRoot/check-metadata.ps1"
    Test-RepositoryMetadata $root
    & "$PSScriptRoot/test-metadata.ps1"
    & "$PSScriptRoot/check-ignores.ps1" $root
    dotnet restore --locked-mode
    dotnet format --no-restore --verify-no-changes
    dotnet build -c Release --no-restore
    dotnet test -c Release --no-build
    $work = Join-Path $root ("artifacts/validation-" + [Guid]::NewGuid().ToString('N'))
    $feed = Join-Path $work 'packages'
    [string[]]$options = if ($WithoutIcon) { @('-p:PackageIcon=') } else { @() }
    dotnet pack src/KeelMatrix.DnsReadiness -c Release --no-build -o $feed @options
    & "$PSScriptRoot/check-package.ps1" -Feed $feed -WithoutIcon:$WithoutIcon
    & "$PSScriptRoot/smoke.ps1" -Feed $feed -Work "$work/consumer"
    Write-Host "Validated artifacts: $feed"
} finally { Pop-Location }
