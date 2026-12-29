#Requires -Version 7.0
<#
.SYNOPSIS
    Runs unit tests with code coverage and enforces ADR-0065 thresholds.

.DESCRIPTION
    Skips integration tests (they require Docker). Collects coverage via
    coverlet, merges per-project reports with reportgenerator, then fails
    if any project in coverage-thresholds.json falls below its threshold.

    Run before opening a PR. Use `-OpenReport` to launch the HTML report.
#>

[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$OutputDirectory = "$PSScriptRoot/../artifacts/coverage",
    [switch]$OpenReport,
    # CI passes -NoBuild so this reuses the build job's output instead of
    # rebuilding (and re-running) the whole solution a second time.
    [switch]$NoBuild,
    # The JSON scripts/ci-select.mjs wrote: runs only its test projects and gates
    # only the assemblies its diff reaches. Without it, everything runs.
    [string]$Selection
)

$ErrorActionPreference = 'Stop'
$repoRoot = Resolve-Path "$PSScriptRoot/.."
$rawDir = Join-Path $OutputDirectory 'raw'
$reportDir = Join-Path $OutputDirectory 'report'

if (Test-Path $OutputDirectory) {
    Remove-Item -Recurse -Force $OutputDirectory
}
New-Item -ItemType Directory -Force -Path $rawDir | Out-Null

if ($Selection) { $Selection = Resolve-Path $Selection }

Push-Location $repoRoot
try {
    Write-Host "==> Running unit tests with coverage ($Configuration)..."
    # One project at a time, each writing into its own results directory.
    # Running the whole solution in one `dotnet test` let MSBuild start several
    # test hosts at once; coverlet instruments an assembly by swapping in a
    # modified copy and restoring it at host exit, so concurrent hosts race over
    # the same files. The loser drops that assembly's coverage rows *and* leaves
    # its DLL and PDB mismatched, which makes every later --no-build run report
    # it as 0.0% until the output is rebuilt (#1142). Sequencing removes the
    # contention rather than detecting it after the fact.
    #
    # Selecting projects directly also retires the old FullyQualifiedName
    # exclusion filter, which existed only to keep Integration.Tests out of a
    # solution-wide run and had to be written against the assembly name because
    # class names like `WebhookIntegration` matched an `!~Integration` substring.
    $testProjects = Get-ChildItem -Path (Join-Path $repoRoot 'tests') -Filter '*.csproj' -Recurse |
        Where-Object { $_.Name -ne 'SmartSentinelEye.Integration.Tests.csproj' } |
        Sort-Object Name
    if ($Selection) {
        $selectedProjects = (Get-Content $Selection -Raw | ConvertFrom-Json).dotnet.testProjects
        $testProjects = @($testProjects | Where-Object {
            $selectedProjects -contains [IO.Path]::GetRelativePath($repoRoot, $_.FullName).Replace('\', '/')
        })
        if ($testProjects.Count -ne $selectedProjects.Count) {
            throw "The selection names $($selectedProjects.Count) test projects and $($testProjects.Count) of them exist."
        }
    }
    if (-not $testProjects) { throw 'No test projects found under tests/.' }

    foreach ($proj in $testProjects) {
        $projectName = [IO.Path]::GetFileNameWithoutExtension($proj.Name)
        Write-Host "  -> $projectName"
        $results = Join-Path $rawDir $projectName
        $testArgs = @(
            'test', '--project', $proj.FullName
            '-c', $Configuration
            '--results-directory', $results
            '--coverlet', '--coverlet-output-format', 'cobertura'
            # Per test, not per project: the window restarts whenever a test
            # finishes. A hang then fails here, with a dump and the names of
            # the running tests, instead of at the job's ceiling as `cancelled`.
            '--hangdump', '--hangdump-type', 'Mini', '--hangdump-timeout', '3m'
        )
        if ($NoBuild) { $testArgs += '--no-build' }
        & dotnet @testArgs
        if ($LASTEXITCODE -ne 0) { throw "dotnet test failed for $projectName (exit $LASTEXITCODE)." }

        # A failed collection does not fail the test run, and the gate would
        # then be computed from less code than it appears to be.
        if (-not (Get-ChildItem -Path $results -Filter 'coverage.cobertura*.xml' -Recurse)) {
            throw "$projectName ran but wrote no coverage report under $results."
        }
    }

    Write-Host "==> Restoring local tools..."
    & dotnet tool restore | Out-Null

    # Every gated assembly and its threshold (ADR-0065).
    $thresholds = Get-Content (Join-Path $PSScriptRoot 'coverage-thresholds.json') -Raw | ConvertFrom-Json -AsHashtable

    Write-Host "==> Merging coverage reports..."
    $assemblyFilter = ($thresholds.Keys | ForEach-Object { "+$_" }) -join ';'

    & dotnet reportgenerator `
        "-reports:$rawDir/**/coverage.cobertura*.xml" `
        "-targetdir:$reportDir" `
        "-reporttypes:Html;TextSummary;Cobertura" `
        "-assemblyfilters:$assemblyFilter" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "reportgenerator failed (exit $LASTEXITCODE)." }

    $cobertura = Join-Path $reportDir 'Cobertura.xml'

    if ($OpenReport) {
        $indexHtml = Join-Path $reportDir 'index.html'
        if (Test-Path $indexHtml) { Start-Process $indexHtml }
    }

    $gateArgs = @('--report', $cobertura, '--report-directory', $reportDir)
    if ($Selection) { $gateArgs += '--selection', $Selection }
    & node (Join-Path $PSScriptRoot 'coverage-gate.mjs') @gateArgs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
finally {
    Pop-Location
}
