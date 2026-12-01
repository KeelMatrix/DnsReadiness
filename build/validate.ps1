#requires -Version 7.4
param([switch]$WithoutIcon)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:KEELMATRIX_NO_TELEMETRY = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$root = (Resolve-Path "$PSScriptRoot/..").Path
Push-Location $root
try {
    foreach ($path in '.vs/ide','x/.idea/workspace.xml','x/a.user','a.suo','a.userprefs','x/TestResults/result.trx','x/build.log','x/index.cache') {
        git check-ignore --no-index -q -- $path
    }
    dotnet restore --locked-mode
    dotnet format --no-restore --verify-no-changes
    dotnet build -c Release --no-restore
    dotnet test -c Release --no-build
    $work = Join-Path $root ("artifacts/validation-" + [Guid]::NewGuid().ToString('N'))
    $feed = Join-Path $work 'packages'
    $options = if ($WithoutIcon) { @('-p:PackageIcon=') } else { @() }
    dotnet pack src/KeelMatrix.DnsReadiness -c Release --no-build -o $feed @options
    & "$PSScriptRoot/check-package.ps1" -Feed $feed -WithoutIcon:$WithoutIcon
    & "$PSScriptRoot/smoke.ps1" -Feed $feed -Work "$work/consumer"
    Write-Host "Validated artifacts: $feed"
} finally { Pop-Location }
