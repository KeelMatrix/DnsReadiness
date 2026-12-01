#requires -Version 7.4
param([Parameter(Mandatory)][string]$Tag)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/..").Path
$version = (dotnet msbuild "$root/src/KeelMatrix.DnsReadiness/KeelMatrix.DnsReadiness.csproj" -getProperty:Version).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $Tag -cne "v$version") { throw 'Tag must match the suffix-free package version.' }
$text = Get-Content "$root/CHANGELOG.md" -Raw
$headings = [regex]::Matches($text,'(?m)^## \[([^\]]+)\](?: - ([^\r\n]+))?\s*$')
if ($headings.Count -lt 2 -or $headings[0].Groups[1].Value -cne 'Unreleased' -or $headings[1].Groups[1].Value -cne $version) { throw 'Finalize the first versioned changelog section.' }
$date = [DateTime]::ParseExact($headings[1].Groups[2].Value,'yyyy-MM-dd',[cultureinfo]::InvariantCulture)
if ($date.Date -gt [DateTime]::UtcNow.Date) { throw 'Release date is in the future.' }
$start = $headings[1].Index + $headings[1].Length
$end = if ($headings.Count -gt 2) { $headings[2].Index } else { $text.Length }
$section = $text.Substring($start,$end-$start)
if ($section -notmatch '(?m)^- \S' -or $section -match '(?i)\b(TBD|planned|unreleased|not yet published)\b') { throw 'The release entry must describe the finished version.' }
