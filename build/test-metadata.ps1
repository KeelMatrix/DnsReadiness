#requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/check-metadata.ps1"
$repo = 'https://github.com/KeelMatrix/DnsReadiness'
$id = 'KeelMatrix.DnsReadiness'
function Model {
    @{
        manifest = @{schemaVersion=1;packages=@{$id=@{visibility='public-product';role='primary'}}}
        projects = @([pscustomobject]@{IsPackable='true';PackageId=$id;PackageTags='keelmatrix-primary;keelmatrix-public-product';PackageProjectUrl=$repo;RepositoryUrl=$repo})
    }
}
$good = Model
Assert-WebsiteMetadata $good.manifest $good.projects
foreach ($change in @(
    {param($m) $m.manifest.packages.Clear()},
    {param($m) $m.manifest.packages['Orphan'] = @{visibility='public-product';role='primary'}},
    {param($m) $m.manifest.packages[$id].role = 'component'},
    {param($m) $m.manifest.packages[$id].visibility = 'internal-package'},
    {param($m) $m.projects += $m.projects[0]},
    {param($m) $m.projects[0].PackageTags += ';keelmatrix-primary'},
    {param($m) $m.projects[0].PackageTags = 'keelmatrix-public-product'},
    {param($m) $m.projects[0].PackageProjectUrl = 'https://example.invalid'},
    {param($m) $m.projects[0].RepositoryUrl = 'https://example.invalid'}
)) {
    $model = Model
    & $change $model
    $rejected = $false
    try { Assert-WebsiteMetadata $model.manifest $model.projects } catch { $rejected = $true }
    if (!$rejected) { throw "Unexpected metadata acceptance: $change" }
}
