#requires -Version 7.4
function Assert-WebsiteMetadata([System.Collections.IDictionary]$Manifest, [object[]]$Projects) {
    if ($Manifest.schemaVersion -ne 1 -or $Manifest.packages -isnot [System.Collections.IDictionary]) {
        throw 'Invalid website metadata schema.'
    }
    $shipping = @($Projects | Where-Object IsPackable -eq 'true')
    if ($shipping.Count -ne 1 -or $Manifest.packages.Count -ne $shipping.Count) { throw 'Expected exactly one shipping project and manifest entry.' }
    $repo = 'https://github.com/KeelMatrix/DnsReadiness'
    foreach ($project in $shipping) {
        $id = $project.PackageId
        $entry = $Manifest.packages[$id]
        if ($id -cne 'KeelMatrix.DnsReadiness' -or $Manifest.packages.Keys -cnotcontains $id -or
            !$entry -or $entry.visibility -cne 'public-product' -or $entry.role -cne 'primary') {
            throw 'The shipping package must be the public primary.'
        }
        $sentinels = @($project.PackageTags -split '[\s;]+' | Where-Object { $_ -like 'keelmatrix-*' } | Sort-Object)
        if (($sentinels -join ',') -cne 'keelmatrix-primary,keelmatrix-public-product') { throw 'Incorrect or duplicate classification tags.' }
        if ($project.PackageProjectUrl -cne $repo -or $project.RepositoryUrl -cne $repo) { throw 'Incorrect package or repository URL.' }
    }
}

function Test-RepositoryMetadata([string]$Root) {
    $files = @(git -C $Root ls-files --cached --others --exclude-standard -- '*.csproj')
    $projects = foreach ($file in $files) {
        $json = dotnet msbuild "$Root/$file" -getProperty:IsPackable,PackageId,PackageTags,PackageProjectUrl,RepositoryUrl
        if ($LASTEXITCODE) { throw "MSBuild evaluation failed for $file" }
        ($json | ConvertFrom-Json).Properties
    }
    $manifest = Get-Content "$Root/keelmatrix.website.json" -Raw | ConvertFrom-Json -AsHashtable
    Assert-WebsiteMetadata $manifest $projects
}
