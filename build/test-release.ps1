#requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/release-notes.ps1"
$version = '0.1.0'
$tag = 'v0.1.0'
$entry = "## [Unreleased]`n`n## [0.1.0] - 2020-02-29`n`n### Added`n`n- Inspect authority observations."
Assert-FirstReleaseNotes $version $tag $entry
function Assert-Rejected([string]$Text, [string]$TagName = $tag, [string]$PackageVersion = $version) {
    try { Assert-FirstReleaseNotes $PackageVersion $TagName $Text } catch { return }
    throw "Unexpected release note acceptance for $TagName and $PackageVersion ($Text)."
}
Assert-Rejected $entry 'v0.2.0'
Assert-Rejected $entry $tag '0.1.1'
foreach ($date in '2025-02-29','2999-12-31','planned','') { Assert-Rejected ($entry.Replace('2020-02-29',$date)) }
foreach ($section in '### Fixed','', "### Added`n- One.`n### Changed") { Assert-Rejected ($entry.Replace('### Added',$section)) }
Assert-Rejected ($entry.Replace('- Inspect authority observations.',''))
Assert-Rejected ($entry + "`n## [0.1.0] - 2020-02-29")
Assert-Rejected ($entry + "`n  ## [0.1.0] - 2020-02-29")
Assert-Rejected ($entry + "`n  ### Changed`n- Other.")
Assert-Rejected ($entry.Replace(' - 2020-02-29',''))
foreach ($marker in 'now','no longer','previously','formerly','used to','fixed','fixes','corrected','resolved','addressed','this removes','this fixes','changed from','TBD','planned','unreleased','not yet published') {
    Assert-Rejected ($entry.Replace('Inspect authority observations.',"$marker in development."))
}
