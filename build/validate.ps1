#requires -Version 7.4
param([switch]$WithoutIcon)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:KEELMATRIX_NO_TELEMETRY = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$previousCache = $env:NUGET_PACKAGES
$env:NUGET_PACKAGES = Join-Path $root 'artifacts/restore/packages'
Push-Location $root
try {
    & "$PSScriptRoot/check-ignores.ps1" $root
    & "$PSScriptRoot/test-ignores.ps1"
    . "$PSScriptRoot/check-metadata.ps1"
    Test-RepositoryMetadata $root
    & "$PSScriptRoot/test-metadata.ps1"
    & "$PSScriptRoot/test-release.ps1"
    dotnet restore --locked-mode --configfile NuGet.config
    dotnet format --no-restore --verify-no-changes
    dotnet build -c Release --no-restore
    dotnet test -c Release --no-build -- RunConfiguration.TreatNoTestsAsError=true
    $work = Join-Path $root ("artifacts/validation-" + [Guid]::NewGuid().ToString('N'))
    $feed = Join-Path $work 'packages'
    [string[]]$options = if ($WithoutIcon) { @('-p:PackageIcon=') } else { @() }
    dotnet pack src/KeelMatrix.DnsReadiness -c Release --no-build -o $feed @options
    & "$PSScriptRoot/check-package.ps1" -Feed $feed -WithoutIcon:$WithoutIcon
    $package = (Get-ChildItem -LiteralPath $feed -Filter '*.nupkg' -File).FullName
    & "$PSScriptRoot/test-release-readmes.ps1" -Package $package -Work "$work/release-fixtures"
    & "$PSScriptRoot/smoke.ps1" -Feed $feed -Work "$work/consumer"
    if ($env:GITHUB_OUTPUT) {
        "package=$package" >> $env:GITHUB_OUTPUT
        "consumer=$work/consumer" >> $env:GITHUB_OUTPUT
    }
    Write-Host "Validated artifacts: $feed"
} finally {
    Pop-Location
    $env:NUGET_PACKAGES = $previousCache
}
