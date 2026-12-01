#requires -Version 7.4
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
foreach ($path in '.vs/ide','x/.idea/workspace.xml','x/a.user','a.suo','a.userprefs','x/TestResults/result.trx','x/build.log','x/index.cache') {
    git -C $Root check-ignore --no-index -q -- $path
    if ($LASTEXITCODE) { throw "Missing Git ignore coverage for $path." }
}
