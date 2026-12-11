#requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$Package,
    [string]$Root = "$PSScriptRoot/.."
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$id = 'KeelMatrix.DnsReadiness'
$version = (dotnet msbuild "$Root/src/$id/$id.csproj" -getProperty:Version).Trim()
. "$PSScriptRoot/release-notes.ps1"
Assert-FirstReleaseNotes -Version $version -Tag $Tag -Text (Get-Content "$Root/CHANGELOG.md" -Raw)

function Assert-NoUnreleasedMarkers([string]$Text, [string]$Source) {
    # Markdown block quotes can wrap the same sentence across several lines.
    $prose = ($Text -replace '(?m)^ {0,3}>[ \t]?', '') -replace '\s+', ' '
    if ($prose -match 'The NuGet package is not available at this time\.') {
        throw "$Source contains the unreleased notice."
    }
    if ($Text -match 'img\.shields\.io/badge/Status-Unreleased-yellow') {
        throw "$Source contains the unreleased badge."
    }
    if ($Text -match '(?m)^ {0,3}##[ \t]+Installation[ \t]+\(Coming Soon\)[ \t]*(?:#+[ \t]*)?\r?$') {
        throw "$Source contains the coming-soon installation heading."
    }
}

$readme = Get-Content -LiteralPath "$Root/README.md" -Raw
Assert-NoUnreleasedMarkers $readme 'Root README'
if ($readme -cnotmatch '(?m)^## Install[ \t]*\r?$') { throw 'Restore the root README installation heading (## Install).' }

$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package))
try {
    $reader = [IO.StreamReader]::new($zip.GetEntry("$id.nuspec").Open())
    try { $metadata = ([xml]$reader.ReadToEnd()).package.metadata } finally { $reader.Dispose() }
    if ($metadata.id -cne $id -or $metadata.version -cne $version -or $metadata.readme -cne 'README.md') {
        throw 'Release package identity, version or README path differs from the pack contract.'
    }
    $reader = [IO.StreamReader]::new($zip.GetEntry($metadata.readme).Open())
    try { Assert-NoUnreleasedMarkers $reader.ReadToEnd() 'Packed README' } finally { $reader.Dispose() }
} finally { $zip.Dispose() }
