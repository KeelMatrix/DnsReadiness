#requires -Version 7.4
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
foreach ($path in '.vs/ide','x/.idea/workspace.xml','x/a.user','a.suo','a.userprefs','x/TestResults/result.trx','x/build.log','x/index.cache',
    '.env','.env.local','nested/.env.test','keelmatrix.telemetry.json','x/keelmatrix.telemetry.json',
    'a.nupkg','x/a.snupkg','local-feed/index.json','x/coverage/coverage.cobertura.xml') {
    git -c core.excludesFile= -C $Root check-ignore --no-index -q -- $path
    if ($LASTEXITCODE) { throw "Missing Git ignore coverage for $path." }
}
foreach ($path in 'NuGet.config','Directory.Packages.props','keelmatrix.website.json','src/KeelMatrix.DnsReadiness/packages.lock.json') {
    git -c core.excludesFile= -C $Root check-ignore --no-index -q -- $path
    if ($LASTEXITCODE -ne 1) { throw "Expected a trackable project file at $path." }
}
