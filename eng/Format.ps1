<#
.SYNOPSIS
    Formats C# and XAML, including ReSharper file layout.
.PARAMETER Include
    Limits formatting to these repository-relative or absolute files.
.EXAMPLE
    .\eng\Format.ps1
#>
param(
    [AllowEmptyCollection()]
    [string[]] $Include
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
if (!$PSBoundParameters.ContainsKey('Include')) {
    $paths = & git -C $repositoryRoot -c core.fsmonitor=false ls-files --cached --others --exclude-standard -z -- src tests
    if ($LASTEXITCODE -ne 0) { throw 'Could not enumerate source files in Git.' }
    $Include = @(($paths -join "`n") -split "`0" | Where-Object { $_ })
}
$files = @(foreach ($path in $Include) {
    $inputPath = if ([IO.Path]::IsPathRooted($path)) { $path } else { Join-Path $repositoryRoot $path }
    $absolute = [IO.Path]::GetFullPath($inputPath)
    if (-not $absolute.StartsWith($repositoryRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Formatting input is outside the repository: '$path'."
    }
    $relative = $absolute.Substring($repositoryRoot.Length + 1).Replace('\', '/')
    if ($relative -match '\.(cs|xaml)$' -and $relative -notmatch '(^|/)(bin|obj|artifacts|TestResults)/' -and
        [IO.File]::Exists($absolute)) {
        # These CLI options split their values, so reject names that would widen the selected scope.
        if (($relative -match '\.cs$' -and $relative.Contains(';')) -or
            ($relative -match '\.xaml$' -and $relative.Contains(','))) {
            throw "The formatter cannot select this filename literally: '$relative'."
        }
        $relative
    }
})
$files = @($files | Sort-Object -Unique)
if ($files.Count -eq 0) {
    Write-Output 'No C# or XAML files to format.'
    return
}
$csharp = @($files | Where-Object { $_ -match '\.cs$' })
$xaml = @($files | Where-Object { $_ -match '\.xaml$' })

Push-Location -LiteralPath $repositoryRoot
try {
    dotnet tool restore --tool-manifest dotnet-tools.json
    if ($LASTEXITCODE -ne 0) { throw 'Could not restore the formatting tools.' }

    if ($csharp.Count -gt 0) {
        # Format linked files in their owning project so Roslyn never merges competing fixes.
        $solutionFile = 'JPSoftworks.SystemCenter.slnx'
        $solution = [xml](Get-Content -Raw -LiteralPath $solutionFile)
        foreach ($project in $solution.SelectNodes('//Project') | Where-Object { $_.Path -like '*.csproj' }) {
            $directory = (Split-Path -Parent $project.Path).Replace('\', '/')
            $projectFiles = @($csharp | Where-Object { $_.StartsWith($directory + '/', [StringComparison]::OrdinalIgnoreCase) } |
                ForEach-Object { $_.Substring($directory.Length + 1) })
            if ($projectFiles.Count -eq 0) { continue }
            Push-Location -LiteralPath $directory
            try {
                dotnet format style (Split-Path -Leaf $project.Path) --exclude-diagnostics IDE0073 --include @projectFiles
                if ($LASTEXITCODE -ne 0) { throw "dotnet format failed for '$($project.Path)'." }
            } finally {
                Pop-Location
            }
        }

        # ReSharper applies file layout, qualifier arrangement and member spacing.
        $cleanupInclude = $csharp -join ';'
        dotnet tool run jb -- cleanupcode $solutionFile --profile=SystemCenter --settings=eng/Format.DotSettings `
            "--include=$cleanupInclude" '--exclude=**/bin/**;**/obj/**;**/artifacts/**;**/TestResults/**' `
            --properties=Platform=x64 --no-build --no-updates --no-buildin-settings
        if ($LASTEXITCODE -ne 0) { throw 'ReSharper formatting failed.' }

        $template = Select-String -LiteralPath '.editorconfig' -Pattern '^file_header_template\s*=\s*(.+)$'
        $header = ($template.Matches[0].Groups[1].Value -split '\\n' | ForEach-Object { "// $_" }) -join "`r`n"
        foreach ($file in $csharp) {
            $path = Join-Path $repositoryRoot $file
            $content = [IO.File]::ReadAllText($path)
            $notice = [regex]::Match($content, '\A\s*(?:(?://[^\r\n]*(?:\r?\n|\z)|/\*[\s\S]*?\*/)\s*)*').Value
            if ($notice -notmatch '\b(copyright|licen[cs]e[d]?|spdx-license-identifier)\b') {
                [IO.File]::WriteAllText($path, "$header`r`n`r`n$content")
            }
        }
    }
    foreach ($file in $xaml) {
        dotnet tool run xstyler -- --config Settings.XamlStyler --file (Join-Path $repositoryRoot $file)
        if ($LASTEXITCODE -ne 0) { throw "XAML Styler failed for '$file'." }
    }
}
finally {
    Pop-Location
}
