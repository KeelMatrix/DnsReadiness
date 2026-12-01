#requires -Version 7.4
param([Parameter(Mandatory)][string]$Tag)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/..").Path
$version = (dotnet msbuild "$root/src/KeelMatrix.DnsReadiness/KeelMatrix.DnsReadiness.csproj" -getProperty:Version).Trim()
. "$PSScriptRoot/release-notes.ps1"
Assert-FirstReleaseNotes -Version $version -Tag $Tag -Text (Get-Content "$root/CHANGELOG.md" -Raw)
