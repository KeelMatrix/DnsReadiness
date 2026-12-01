#requires -Version 7.4
function Assert-FirstReleaseNotes([string]$Version, [string]$Tag, [string]$Text) {
    if ($Version -cnotmatch '^\d+\.\d+\.\d+$' -or $Tag -cne "v$Version") { throw 'Tag must match the suffix-free package version.' }
    $text = $Text.Replace("`r`n", "`n")
    $sections = [regex]::Matches($text, '(?m)^ {0,3}##[ \t]+([^\n]+?)[ \t]*$')
    $versionHeading = '^\[' + [regex]::Escape($Version) + '\] - (\d{4}-\d{2}-\d{2})$'
    if ($sections.Count -ne 2 -or $sections[0].Groups[1].Value -cne '[Unreleased]' -or
        $sections[1].Groups[1].Value -cnotmatch $versionHeading) { throw 'Expected Unreleased followed by a single dated first release.' }
    $date = [DateTime]::ParseExact($Matches[1], 'yyyy-MM-dd', [cultureinfo]::InvariantCulture)
    if ($date.Date -gt [DateTime]::UtcNow.Date) { throw 'Release date is in the future.' }
    $entry = $text.Substring($sections[1].Index + $sections[1].Length).Trim()
    $paragraphs = $entry -split '\n'
    if ($paragraphs[0] -cne '### Added' -or @($paragraphs -match '^ {0,3}#{1,6}\s').Count -ne 1 -or
        $entry -notmatch '(?m)^- \S') { throw 'The first release requires one populated Added section.' }
    if ($entry -match '\b(TBD|planned|unreleased|not yet published|now|no longer|previously|formerly|used to|fixed|fixes|corrected|resolved|addressed|this removes|this fixes|changed from)\b') {
        throw 'Describe the finished capabilities of the first public version.'
    }
}
