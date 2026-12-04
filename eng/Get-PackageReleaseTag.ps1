<#
.SYNOPSIS
Reads the release tag from the package manifest and checks its changelog notes.
#>

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$config = & (Join-Path $PSScriptRoot 'Get-PackageConfig.ps1')
[xml] $manifest = Get-Content -LiteralPath $config.PackageManifestPath -Raw
$packageVersion = [string] $manifest.Package.Identity.Version
if ($packageVersion -notmatch '^[0-9]+\.[0-9]+\.[0-9]+\.0$') {
    throw 'The package version must use MAJOR.MINOR.PATCH.0.'
}
$version = & (Join-Path $PSScriptRoot 'Get-ReleaseVersion.ps1') -Tag "v$packageVersion"
$tag = "v$($version.ToString(3))"
$null = & (Join-Path $PSScriptRoot 'Get-ReleaseNotes.ps1') -Tag $tag
return $tag
