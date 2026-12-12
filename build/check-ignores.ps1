#requires -Version 7.4
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$ignored = foreach ($sample in '.vs/ide','.idea/workspace.xml','.vscode/settings.json','a.user','a.suo','a.userprefs',
    'TestResults/result.trx','build.log','index.cache','.DS_Store','Thumbs.db','bin/app.dll','obj/project.assets.json',
    'artifacts/output.txt','coverage/coverage.cobertura.xml') {
    $sample
    "x/$sample"
}
$ignored += '.env','.env.local','nested/.env.test','keelmatrix.telemetry.json','x/keelmatrix.telemetry.json',
    'a.nupkg','x/a.snupkg','local-feed/index.json'
$trackable = 'NuGet.config','Directory.Packages.props','keelmatrix.website.json','src/KeelMatrix.DnsReadiness/packages.lock.json',
    'src/KeelMatrix.DnsReadiness/KeelMatrix.DnsReadiness.csproj','src/KeelMatrix.DnsReadiness/DnsNames.cs'

# Request one record per path, including non-matches. Only the root .gitignore can supply required coverage.
$paths = $ignored + $trackable
$records = @(git -C $Root -c core.excludesFile= -c core.ignoreCase=false check-ignore --no-index --verbose --non-matching -- $paths)
if ($LASTEXITCODE -notin 0,1 -or $records.Count -ne $paths.Count) {
    throw "git check-ignore failed (exit $LASTEXITCODE)."
}
for ($i = 0; $i -lt $paths.Count; $i++) {
    $match, $path = $records[$i] -split "`t",2
    if ($path -cne $paths[$i]) { throw "Unexpected git check-ignore result for $($paths[$i])." }
    $source, $line, $pattern = $match -split ':',3
    $excluded = $pattern -and !$pattern.StartsWith('!')
    if ($path -cin $ignored) {
        if (!$excluded -or $source -cne '.gitignore') { throw "Missing Git ignore coverage for $path." }
    } elseif ($excluded) {
        throw "Expected a trackable project file at $path."
    }
}
