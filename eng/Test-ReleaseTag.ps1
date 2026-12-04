<#
.SYNOPSIS
Checks release metadata and tagging with a local repository fixture and mocked GitHub CLI calls.
#>

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Test-PublishingFixture.ps1')
function Get-ReleaseStep([string] $Workflow, [string] $Name) {
    $pattern = '(?ms)^      - name: ' + [regex]::Escape($Name) + '\r?\n(?:(?!^      - ).)*?^        run: \|\r?\n(?<script>(?:^          [^\r\n]*(?:\r?\n|\z)|^\r?\n)+)'
    $match = [regex]::Match($Workflow, $pattern)
    if (-not $match.Success) { throw "Workflow step was not found: '$Name'." }
    return [scriptblock]::Create(($match.Groups['script'].Value -replace '(?m)^          ', ''))
}
$tagWorkflow = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../.github/workflows/tag-release.yml') -Raw
$releaseWorkflow = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../.github/workflows/release.yml') -Raw
$readTag = Get-ReleaseStep $tagWorkflow 'Read release tag'
$tagRelease = Get-ReleaseStep $tagWorkflow 'Create or reuse release tag'
$validateRelease = Get-ReleaseStep $releaseWorkflow 'Validate release metadata'
$testRoot = Join-Path ([IO.Path]::GetTempPath()) "Release Tag Tests-$([guid]::NewGuid().ToString('N'))"
$engRoot = Join-Path $testRoot 'eng'
New-Item -ItemType Directory -Path $engRoot | Out-Null
$configPath = New-TestWorkflowRepository -Directory $testRoot
Copy-Item -LiteralPath $configPath -Destination $engRoot
(Get-Content -LiteralPath (Join-Path $testRoot 'CmdPal.Extension.props') -Raw).Replace("::NormalizeDirectory('`$(MSBuildThisFileDirectory)')", "::NormalizeDirectory('`$(MSBuildThisFileDirectory)', '..')") |
    Set-Content -LiteralPath (Join-Path $engRoot 'CmdPal.Extension.props')
foreach ($name in @('Get-PackageReleaseTag.ps1', 'Get-ReleaseVersion.ps1', 'Get-ReleaseNotes.ps1', 'Get-PackageConfig.ps1', 'Get-MSBuildEvaluation.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $engRoot
}
$manifestPath = Join-Path $testRoot 'Package.appxmanifest'
$manifestTemplate = Get-Content -LiteralPath $manifestPath -Raw
$changelogPath = Join-Path $testRoot 'CHANGELOG.md'
$names = @('GITHUB_REPOSITORY', 'GITHUB_SHA', 'GITHUB_REF_TYPE', 'GITHUB_EVENT_NAME', 'GITHUB_OUTPUT', 'GITHUB_STEP_SUMMARY', 'RELEASE_TAG')
$originalEnvironment = @{}
foreach ($name in $names) { $originalEnvironment[$name] = [Environment]::GetEnvironmentVariable($name) }
$originalExitCode = Get-Variable LASTEXITCODE -ValueOnly -ErrorAction SilentlyContinue

function Reset-TestCase([string] $Version = '0.4.0.0', [string] $Tag = 'v0.4.0') {
    $env:GITHUB_REPOSITORY = 'example/Extension'
    $env:GITHUB_SHA = 'a' * 40
    $env:GITHUB_REF_TYPE = 'branch'
    $env:GITHUB_EVENT_NAME = 'workflow_dispatch'
    $env:RELEASE_TAG = $Tag
    $env:GITHUB_OUTPUT = Join-Path $testRoot 'output.txt'
    $env:GITHUB_STEP_SUMMARY = Join-Path $testRoot 'summary.md'
    Set-Content -LiteralPath $env:GITHUB_OUTPUT -Value '' -NoNewline
    Set-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value ''
    Set-Content -LiteralPath $manifestPath -Value $manifestTemplate.Replace('0.4.0.0', $Version)
    Set-Content -LiteralPath $changelogPath -Value ("## [{0}]`n`nRelease notes." -f $Tag.Substring(1))
    $script:state = @{
        Tag = $Tag; Refs = @(); Calls = [Collections.Generic.List[string]]::new()
        ListExitCode = 0; CreateExitCode = 0
    }
}

function gh {
    $arguments = $args -join '|'
    if ($arguments -ceq "api|repos/example/Extension/git/matching-refs/tags/$($state.Tag)") {
        $state.Calls.Add('list')
        $global:LASTEXITCODE = $state.ListExitCode
        return ConvertTo-Json -InputObject $state.Refs -Depth 5 -Compress
    }
    if ($arguments -ceq "api|--method|POST|repos/example/Extension/git/refs|-f|ref=refs/tags/$($state.Tag)|-f|sha=$('a' * 40)") {
        $state.Calls.Add('create')
        $global:LASTEXITCODE = $state.CreateExitCode
        return
    }
    throw "Unexpected GitHub CLI call: $arguments"
}

function Assert-Rejected([scriptblock] $Step, [string] $ExpectedMessage) {
    $failure = $null
    try { & $Step | Out-Null }
    catch { $failure = $_.Exception.Message }
    if ($null -eq $failure -or $failure -notlike "*$ExpectedMessage*") {
        throw "Expected '$ExpectedMessage', received '$failure'."
    }
}

function Assert-StepOutputs([string[]] $Expected) {
    $actual = (Get-Content -LiteralPath $env:GITHUB_OUTPUT) -join '|'
    if ($actual -cne ($Expected -join '|')) {
        throw "Expected workflow outputs '$($Expected -join '|')', received '$actual'."
    }
}

Push-Location $testRoot
try {
    foreach ($case in @(@('0.4.0.0', 'v0.4.0'), @('2.3.4.0', 'v2.3.4'))) {
        Reset-TestCase -Version $case[0] -Tag $case[1]
        & $readTag
        Assert-StepOutputs "tag=$($case[1])"
        if ($state.Calls.Count -ne 0) { throw 'Reading release metadata must not call GitHub.' }
        & $tagRelease
        if ($state.Calls -join ',' -ne 'list,create') { throw 'A new version must create its tag once.' }
    }

    foreach ($type in @('commit', 'tag')) {
        Reset-TestCase
        $state.Refs = @(@{ ref = 'refs/tags/v0.4.0'; object = @{ type = $type; sha = 'b' * 40 } })
        Assert-Rejected $tagRelease 'already exists'
        if ($state.Calls -join ',' -ne 'list') { throw 'A tag pointing to a different source must be left untouched.' }
    }

    Reset-TestCase
    $state.Refs = @(@{ ref = 'refs/tags/v0.4.0'; object = @{ type = 'commit'; sha = $env:GITHUB_SHA } })
    & $tagRelease
    if ($state.Calls -join ',' -ne 'list') { throw 'A retry must reuse the tag at the same commit.' }

    Reset-TestCase
    $state.Refs = @(@{ ref = 'refs/tags/v0.4.01' })
    & $tagRelease
    if ($state.Calls -join ',' -ne 'list,create') { throw 'A tag with the same prefix must not block a new tag.' }

    foreach ($version in @('0.4.0', '0.4.0.1', '0.4.0-beta', '', 'invalid')) {
        Reset-TestCase -Version $version
        Assert-Rejected $readTag 'MAJOR.MINOR.PATCH.0'
        if ($state.Calls.Count -ne 0) { throw 'An invalid package version must not reach GitHub.' }
    }

    Reset-TestCase -Version '65536.0.0.0'
    Assert-Rejected $readTag 'between 0 and 65535'
    if ($state.Calls.Count -ne 0) { throw 'An out-of-range version must not reach GitHub.' }

    Reset-TestCase
    $env:GITHUB_REF_TYPE = 'tag'
    Assert-Rejected $readTag 'branch to release'
    if ($state.Calls.Count -ne 0) { throw 'A tag ref must not create another tag.' }

    Reset-TestCase
    $state.ListExitCode = 1
    Assert-Rejected $tagRelease 'Unable to check'
    if ($state.Calls -join ',' -ne 'list') { throw 'Tag lookup failure must stop before creating a tag.' }

    Reset-TestCase
    $state.CreateExitCode = 1
    Assert-Rejected $tagRelease 'Unable to create'
    if ($state.Calls -join ',' -ne 'list,create') { throw 'A rejected or concurrent tag creation must not start Release.' }

    Reset-TestCase
    $env:RELEASE_TAG = 'v0.4.0.0'
    & $validateRelease
    Assert-StepOutputs @('tag=v0.4.0.0', 'version=0.4.0.0')

    Reset-TestCase
    $env:RELEASE_TAG = ''
    Assert-Rejected $validateRelease 'Enter an existing release tag'
    $env:GITHUB_EVENT_NAME = 'push'
    & $validateRelease
    Assert-StepOutputs @()
    if ($state.Calls.Count -ne 0) { throw 'Branch validation must not call GitHub.' }

    Reset-TestCase
    Set-Content -LiteralPath $changelogPath -Value '## [Unreleased]'
    Assert-Rejected $readTag 'No release notes found'
    Assert-Rejected $validateRelease 'No release notes found'
    Assert-StepOutputs @()

    Write-Output 'Passed release metadata, branch validation, tag creation, retry, and API failure checks.'
}
finally {
    Pop-Location
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $originalEnvironment[$name]) }
    $global:LASTEXITCODE = if ($null -eq $originalExitCode) { 0 } else { $originalExitCode }
    Get-ChildItem -LiteralPath $engRoot -File | Remove-Item -Force
    Remove-Item -LiteralPath $engRoot
    Get-ChildItem -LiteralPath $testRoot -File | Remove-Item -Force
    Remove-Item -LiteralPath $testRoot
}
