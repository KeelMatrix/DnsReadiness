#requires -Version 7.4
param([Parameter(Mandatory)][string]$Feed, [switch]$WithoutIcon)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$id = 'KeelMatrix.DnsReadiness'
$repo = 'https://github.com/KeelMatrix/DnsReadiness'
$manifest = Get-Content "$root/keelmatrix.website.json" -Raw | ConvertFrom-Json -AsHashtable
if ($manifest.schemaVersion -ne 1 -or $manifest.packages.Count -ne 1 -or !$manifest.packages.Contains($id) -or
    $manifest.packages[$id].visibility -cne 'public-product' -or $manifest.packages[$id].role -cne 'primary') {
    throw 'Website classification must contain the one public primary package.'
}
$commit = (git -C $root rev-parse HEAD)
if ($LASTEXITCODE -or !$commit) { throw 'Cannot determine repository commit.' }
$expected = @("$id.0.1.0.nupkg","$id.0.1.0.snupkg")
if (Compare-Object $expected @(Get-ChildItem -File $Feed | ForEach-Object Name)) { throw 'Unexpected archive set.' }
function HashEntry($Entry) {
    $stream = $Entry.Open()
    try { [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) } finally { $stream.Dispose() }
}
foreach ($name in $expected) {
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path "$Feed/$name"))
    try {
        $entry = $zip.GetEntry("$id.nuspec")
        $reader = [IO.StreamReader]::new($entry.Open())
        try { $metadata = ([xml]$reader.ReadToEnd()).package.metadata } finally { $reader.Dispose() }
        if ($metadata.id -cne $id -or $metadata.version -ne '0.1.0' -or
            $metadata.projectUrl.TrimEnd('/') -cne $repo -or $metadata.repository.url.TrimEnd('/') -cne $repo -or
            $metadata.repository.commit -ne $commit) { throw "Incorrect identity in $name" }
        $tags = @($metadata.tags -split '[\s;]+' | Where-Object { $_ -like 'keelmatrix-*' } | Sort-Object)
        if (($tags -join ',') -cne 'keelmatrix-primary,keelmatrix-public-product') { throw 'Incorrect package classification tags.' }
        $symbols = $name.EndsWith('.snupkg')
        $allowed = @("$id.nuspec",'[Content_Types].xml','_rels/.rels')
        foreach ($tfm in 'net8.0','netstandard2.0') {
            if ($symbols) { $allowed += "lib/$tfm/$id.pdb" }
            else { $allowed += "lib/$tfm/$id.dll","lib/$tfm/$id.xml" }
        }
        $groups = @($metadata.dependencies.group)
        if ((@($groups.targetFramework | Sort-Object) -join ',') -cne '.NETStandard2.0,net8.0') { throw 'Missing dependency group.' }
        foreach ($group in $groups) {
            $deps = @($group.dependency | ForEach-Object { "$($_.id)=$($_.version)" } | Sort-Object)
            $expectedDeps = @('DnsClientX=[2.3.1]', 'KeelMatrix.Telemetry=[0.1.1]')
            if ($group.targetFramework -ceq '.NETStandard2.0') { $expectedDeps += 'System.Text.Json=10.0.16' }
            if (($deps -join ',') -cne ($expectedDeps -join ',')) { throw "Incorrect runtime dependencies for $($group.targetFramework): $deps" }
        }
        if (!$symbols) {
            if ($metadata.authors -cne 'KeelMatrix' -or $metadata.license.InnerText -cne 'MIT') { throw 'Incorrect package author or license.' }
            $allowed += 'README.md','LICENSE','THIRD-PARTY-NOTICES.md','PRIVACY.md','SECURITY.md'
            foreach ($document in 'PRIVACY.md','SECURITY.md') {
                $packed = $zip.GetEntry($document)
                if (!$packed -or (HashEntry $packed) -ne (Get-FileHash "$root/$document").Hash) { throw "Incorrect or missing $document." }
            }
            if (!$WithoutIcon) {
                $allowed += 'icon.png'
                if ($metadata.icon -cne 'icon.png' -or (HashEntry $zip.GetEntry('icon.png')) -ne (Get-FileHash "$root/icon.png").Hash) { throw 'Incorrect package icon.' }
                $bytes = [IO.File]::ReadAllBytes("$root/icon.png")
                if ($bytes.Length -gt 200KB -or [Convert]::ToHexString($bytes[0..7]) -ne '89504E470D0A1A0A' -or
                    [Convert]::ToHexString($bytes[16..23]) -ne '0000020000000200') { throw 'Incorrect icon dimensions, format or size.' }
            } elseif ($metadata.icon) { throw 'Unexpected development icon metadata.' }
            if ($metadata.readme -cne 'README.md' -or (HashEntry $zip.GetEntry('README.md')) -ne (Get-FileHash "$root/src/$id/README.md").Hash) { throw 'Incorrect packed README.' }
        }
        $contents = @($zip.Entries.FullName | Where-Object { $_ -notmatch '^package/services/metadata/core-properties/(?:[a-f0-9]{32}|nuget)\.psmdcp$' })
        if (Compare-Object $allowed $contents -CaseSensitive) { throw "Unexpected contents in $name : $contents" }
    } finally { $zip.Dispose() }
}
Write-Host "Package and symbols match $commit."
