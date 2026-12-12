#requires -Version 7.4
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$guard = "$PSScriptRoot/check-ignores.ps1"
$rules = Get-Content -LiteralPath "$PSScriptRoot/../.gitignore"
$cases = [ordered]@{
    '.vs/' = '.vs/ide'
    '.idea/' = '.idea/workspace.xml'
    '.vscode/' = '.vscode/settings.json'
    '*.user' = 'a.user'
    '*.suo' = 'a.suo'
    '*.userprefs' = 'a.userprefs'
    'TestResults/' = 'TestResults/result.trx'
    '*.log' = 'build.log'
    '*.cache' = 'index.cache'
    '.DS_Store' = '.DS_Store'
    'Thumbs.db' = 'Thumbs.db'
    'bin/' = 'bin/app.dll'
    'obj/' = 'obj/project.assets.json'
    'artifacts/' = 'artifacts/output.txt'
    'coverage/' = 'coverage/coverage.cobertura.xml'
}

function Assert-Rejected([string]$Expected) {
    try { & $guard -Root $fixture } catch {
        if ($_.Exception.Message -cne $Expected) { throw }
        return
    }
    throw "Ignore validation passed unexpectedly. Expected: $Expected"
}

$fixture = [IO.Directory]::CreateTempSubdirectory('ignore-tests-').FullName
try {
    git init --quiet --template= $fixture
    # Simulate a machine that already ignores all the artifacts and even C# source.
    New-Item -ItemType Directory -Path "$fixture/.git/info" -Force | Out-Null
    $cases.Keys | Set-Content -LiteralPath "$fixture/.git/info/exclude"
    $cases.Keys + '*.cs' | Set-Content -LiteralPath "$fixture/excludes"
    git config --file "$fixture/.git/config" core.excludesFile "$fixture/excludes"

    $file = "$fixture/.gitignore"
    $rules | Set-Content -LiteralPath $file
    & $guard -Root $fixture

    foreach ($case in $cases.GetEnumerator()) {
        $remaining = $rules -cne $case.Key
        $remaining | Set-Content -LiteralPath $file
        Assert-Rejected "Missing Git ignore coverage for $($case.Value)."

        $remaining + "/$($case.Key)" | Set-Content -LiteralPath $file
        Assert-Rejected "Missing Git ignore coverage for x/$($case.Value)."
    }
    $rules + '!x/a.user' | Set-Content -LiteralPath $file
    Assert-Rejected 'Missing Git ignore coverage for x/a.user.'

    foreach ($path in 'NuGet.config','Directory.Packages.props','keelmatrix.website.json','src/KeelMatrix.DnsReadiness/packages.lock.json',
        'src/KeelMatrix.DnsReadiness/KeelMatrix.DnsReadiness.csproj','src/KeelMatrix.DnsReadiness/DnsNames.cs') {
        $rules + "/$path" | Set-Content -LiteralPath $file
        Assert-Rejected "Expected a trackable project file at $path."
    }
    Write-Host "Verified $($cases.Count) ignore rules at the root and in subdirectories, negation and project file tracking."
} finally {
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
