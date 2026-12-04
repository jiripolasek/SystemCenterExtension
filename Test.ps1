#requires -Version 7.0

<#
.SYNOPSIS
Builds and runs the managed checks for x64 or ARM64. Use -BinLog to save MSBuild logs.
#>
[CmdletBinding()]
param(
    [string] $Configuration,
    [ValidateSet('x64', 'ARM64')]
    [string] $Platform = ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64' ? 'ARM64' : 'x64'),
    [switch] $BinLog,
    [switch] $SmokeOnly
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if ($Platform -eq 'ARM64' -and [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'Arm64') {
    throw 'ARM64 tests require Windows on ARM64. To cross-build the package, use .\Build.ps1 -Platform ARM64.'
}
$testProjects = if (!$SmokeOnly) { & "$PSScriptRoot/eng/Get-WorkflowConfig.ps1" -TestProjectsOnly }
$config = & "$PSScriptRoot/eng/Get-PackageConfig.ps1" -Configuration $Configuration -Platform $Platform
$runtime = $config.RuntimeIdentifiers[$Platform]
if (!$runtime) { throw "Platform '$Platform' is not configured for tests." }
if (!$Configuration) { $Configuration = $config.DefaultConfiguration }

$logArguments = @()
if ($BinLog) {
    $artifactsPath = [IO.Path]::GetFullPath($config.ArtifactsPath, $config.RepositoryRoot)
    $logDirectory = [IO.Directory]::CreateDirectory((Join-Path $artifactsPath 'logs')).FullName
    Write-Host "Writing MSBuild logs and test results to $logDirectory"
}

foreach ($project in $testProjects) {
    $projectPath = Join-Path $PSScriptRoot $project
    if ($BinLog) {
        $projectName = [IO.Path]::GetFileNameWithoutExtension($project)
        $logArguments = @(
            "-bl:$logDirectory/$projectName-{}.binlog"
            '--logger', "trx;LogFilePrefix=$projectName"
            '--results-directory', $logDirectory
        )
    }

    dotnet test $projectPath --configuration $Configuration --runtime $runtime "-p:Platform=$Platform" -p:SkipKillRunningExecutable=true @logArguments
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$buildArgs = @("-p:Configuration=$Configuration", "-p:Platform=$Platform", "-p:RuntimeIdentifier=$runtime",
    '-p:PublishAot=false', '-p:PublishTrimmed=false')
$buildLog = if ($BinLog) { "-bl:$logDirectory/smoke-build-{}.binlog" }
dotnet build $config.AppProjectPath @buildArgs @buildLog
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$assemblyPath = dotnet msbuild $config.AppProjectPath @buildArgs -nologo -getProperty:TargetPath
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet tool exec PowerShell@7.7.0 -- -NoProfile -File "$PSScriptRoot/tests/Smoke.ps1" -AssemblyPath $assemblyPath
exit $LASTEXITCODE
