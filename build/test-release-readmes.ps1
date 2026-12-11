#requires -Version 7.4
param([Parameter(Mandatory)][string]$Package, [Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
$id = 'KeelMatrix.DnsReadiness'
$project = New-Item -ItemType Directory -Path "$Work/src/$id" -Force
Copy-Item -LiteralPath "$PSScriptRoot/../src/$id/$id.csproj" -Destination $project
$rootReadme = Join-Path $Work 'README.md'
$final = @'
# KeelMatrix.DnsReadiness

![CI](https://img.shields.io/badge/CI-passing-green)

> [!IMPORTANT]
> Use a trusted bootstrap resolver.

## Install

`dotnet add package KeelMatrix.DnsReadiness --version 0.1.0`
'@
$final | Set-Content -LiteralPath $rootReadme
"## [Unreleased]`n`n## [0.1.0] - 2020-02-29`n`n### Added`n`n- Inspect DNS observations." |
    Set-Content -LiteralPath "$Work/CHANGELOG.md"
$check = "$PSScriptRoot/check-release.ps1"
$arguments = @{ Tag = 'v0.1.0'; Root = $Work; Package = $Package }
& $check @arguments

function Assert-Rejected([string]$Expected) {
    try { & $check @arguments } catch {
        if ($_.Exception.Message -cne $Expected) { throw }
        return
    }
    throw "Release validation passed unexpectedly. Expected: $Expected"
}

$markers = [ordered]@{
    'unreleased notice' = @'
> [!IMPORTANT]
> This project is currently under active development and has not yet
> been released. The NuGet package is not available at this time.
> Installation instructions are provided in anticipation of the first
> public release.
'@
    'unreleased badge' = '![Status: Unreleased](https://img.shields.io/badge/Status-Unreleased-yellow)'
    'coming-soon installation heading' = '## Installation (Coming Soon)'
}
foreach ($marker in $markers.GetEnumerator()) {
    "$final`r`n`r`n$($marker.Value)" | Set-Content -LiteralPath $rootReadme
    Assert-Rejected "Root README contains the $($marker.Key)."
}
$final.Replace('## Install', '## Setup') | Set-Content -LiteralPath $rootReadme
Assert-Rejected 'Restore the root README installation heading (## Install).'
$final | Set-Content -LiteralPath $rootReadme

# Change only the README in a disposable copy of the inspected shipping package.
$arguments.Package = Join-Path $Work (Split-Path -Leaf $Package)
Copy-Item -LiteralPath $Package -Destination $arguments.Package
foreach ($marker in $markers.GetEnumerator()) {
    $zip = [IO.Compression.ZipFile]::Open($arguments.Package, 'Update')
    try {
        $stream = $zip.GetEntry('README.md').Open()
        $writer = [IO.StreamWriter]::new($stream)
        try {
            $stream.SetLength(0)
            $writer.Write("$final`n`n$($marker.Value)")
        } finally { $writer.Dispose() }
    } finally { $zip.Dispose() }
    Assert-Rejected "Packed README contains the $($marker.Key)."
}
Write-Host 'Release check accepted finalized inputs and rejected each unreleased marker in the root and packed READMEs.'
