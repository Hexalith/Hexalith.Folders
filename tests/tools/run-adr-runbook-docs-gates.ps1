#Requires -Version 7

param(
    [Alias('NoRestore')]
    [switch]$SkipRestoreBuild,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [Alias('ReportPath')]
    [string]$OutputPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Error 'ADR-RUNBOOK-DOCS-PREREQUISITE-DRIFT: dotnet SDK not found on PATH. Install .NET SDK per global.json before running the ADR/runbook docs gate.'
    exit 1
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $scriptRoot 'behavioral-trx-gate-helpers.ps1')

$toolsParent = Join-Path $scriptRoot '..'
$repositoryRoot = (Resolve-Path (Join-Path $toolsParent '..')).ProviderPath
$reportTarget = Resolve-GateReportTarget `
    -RepositoryRoot $repositoryRoot `
    -DefaultRelativePath '_bmad-output/gates/adr-runbook-docs/latest.json' `
    -OutputPath $OutputPath
$reportDirectory = $reportTarget.Directory
$reportPath = $reportTarget.FullPath
$reportPathMetadata = $reportTarget.ReportPathMetadata
$pushed = $false
$trxDirectory = $null
$testProject = 'tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj'
$testClass = 'Hexalith.Folders.Contracts.Tests.Deployment.AdrRunbookDocsConformanceTests'

# <!-- adr-runbook-source-of-truth -->
# ADR|contract|0002-contract-spine-single-source-of-truth.md|C0,A-1,A-2,A-3,C13
# ADR|provider|0003-provider-abstraction-and-capability-model.md|A-6,A-7,C12
# ADR|idempotency|0004-per-command-canonical-idempotency.md|A-9,D-7
# ADR|security|0005-layered-authorization-and-oidc.md|S-4,S-2,S-6,C9
# ADR|observability|0006-observability-and-operational-signals.md|I-6,I-7,C2
# ADR|deployment|0007-container-deployment-with-dapr.md|I-2,I-3,I-4,I-1
# RUNBOOK|tenant deletion|tenant-deletion.md|preserved
# RUNBOOK|retention|retention.md|new
# RUNBOOK|alerts|alerts.md|new
# RUNBOOK|rollback|rollback.md|new
# RUNBOOK|backup and restore|backup-restore.md|new
# RUNBOOK|provider drift|provider-drift.md|new
# RUNBOOK|reconciliation|reconciliation.md|new
# RUNBOOK|incident-mode operations|incident-mode.md|new
# <!-- /adr-runbook-source-of-truth -->

$adrInventory = @()
$runbookInventory = @()
$inManifest = $false
foreach ($manifestLine in (Get-Content -LiteralPath $MyInvocation.MyCommand.Path)) {
    $trimmed = $manifestLine.Trim()
    if ($trimmed -ceq '# <!-- adr-runbook-source-of-truth -->') {
        $inManifest = $true
        continue
    }

    if ($trimmed -ceq '# <!-- /adr-runbook-source-of-truth -->') {
        $inManifest = $false
        break
    }

    if (-not $inManifest) {
        continue
    }

    if ($trimmed -match '^# ADR\|([^|]+)\|([^|]+)\|([^|]+)$') {
        $decisionIds = @($Matches[3].Split(',', [System.StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { $_.Trim() })
        $adrInventory += [ordered]@{
            area = $Matches[1].Trim()
            file = $Matches[2].Trim()
            decision_ids = $decisionIds
        }
    }
    elseif ($trimmed -match '^# RUNBOOK\|([^|]+)\|([^|]+)\|(new|preserved)$') {
        $runbookInventory += [ordered]@{
            topic = $Matches[1].Trim()
            file = $Matches[2].Trim()
            preserved = ($Matches[3].Trim() -ceq 'preserved')
        }
    }
}

function Get-SourceCommit {
    $commit = ''
    try {
        $commit = (& git -C $repositoryRoot rev-parse HEAD 2>$null)
        if ($null -ne $commit) {
            $commit = ([string]$commit).Trim()
        }
    }
    catch {
        $commit = ''
    }

    if ([string]::IsNullOrWhiteSpace($commit)) {
        return 'NO_VCS'
    }

    return $commit
}

function Write-AdrRunbookDocsReport {
    param(
        [Parameter(Mandatory = $true)][string]$Status,
        [int]$ExitCode = 0,
        [int]$DiscoveredTestCount = 0,
        [int]$ExecutedTestCount = 0,
        [int]$PassedTestCount = 0
    )

    [ordered]@{
        gate = 'adr-runbook-docs'
        status = $Status
        exit_code = $ExitCode
        diagnostic_policy = 'metadata-only'
        report_path = $reportPathMetadata
        source_commit = Get-SourceCommit
        test_project = 'tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj'
        discovered_test_count = $DiscoveredTestCount
        executed_test_count = $ExecutedTestCount
        passed_test_count = $PassedTestCount
        adr_total = $adrInventory.Count
        runbook_total = $runbookInventory.Count
        canonical_inputs = @(
            'docs/adrs/index.md',
            'docs/runbooks/index.md',
            'docs/adrs/0000-template.md',
            'docs/adrs/0001-folder-domain-processor-persistence.md',
            '_bmad-output/planning-artifacts/architecture.md',
            'tests/tools/run-adr-runbook-docs-gates.ps1',
            'tests/tools/run-baseline-ci-gates.ps1'
        )
        surfaces = @(
            'adr-set',
            'adr-template-preserved',
            'runbook-set',
            'adr-index',
            'runbook-index',
            'architecture-decision-citations',
            'metadata-only',
            'ci-wiring'
        )
        adr_inventory = $adrInventory
        runbook_inventory = $runbookInventory
    } | ConvertTo-Json -Depth 8 | Set-Content -Path $reportPath -Encoding utf8NoBOM
}

try {
    Push-Location $repositoryRoot
    $pushed = $true

    New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
    Write-AdrRunbookDocsReport -Status 'discovered'

    if (-not $SkipRestoreBuild) {
        $dependencyArguments = if ($Configuration -eq 'Release') {
            @('-p:UseNuGetDeps=true')
        }
        else {
            @('-p:UseHexalithProjectReferences=true', '-p:UseNuGetDeps=false')
        }
        dotnet build $testProject --configuration $Configuration -m:1 @dependencyArguments
        if ($LASTEXITCODE -ne 0) {
            Write-AdrRunbookDocsReport -Status 'failed' -ExitCode $LASTEXITCODE
            exit $LASTEXITCODE
        }
    }

    $discoveryOutput = dotnet test --project $testProject --configuration $Configuration --no-build `
        --filter-class $testClass --list-tests 2>&1
    $discoveryExitCode = $LASTEXITCODE
    $discovery = Parse-MtpDiscoveredTests `
        -CommandOutput $discoveryOutput `
        -CommandExitCode $discoveryExitCode `
        -ExpectedClasses @($testClass) `
        -GatePrefix 'ADR-RUNBOOK-DOCS'
    if (-not $discovery.Passed) {
        Write-AdrRunbookDocsReport -Status 'failed' -ExitCode 1
        Write-Error $discovery.Message
        exit 1
    }

    $trxName = 'adr-runbook-docs-conformance.trx'
    $trxDirectory = [IO.Directory]::CreateTempSubdirectory('folders-conformance-').FullName
    $trxPath = Join-Path $trxDirectory $trxName

    dotnet test --project $testProject --configuration $Configuration --no-build `
        --filter-class $testClass --results-directory $trxDirectory `
        --report-xunit-trx --report-xunit-trx-filename $trxName 2>&1 | Out-Null
    $testExitCode = $LASTEXITCODE
    if ($testExitCode -ne 0) {
        Write-Host "The conformance test runner exited with code $testExitCode."
        Write-AdrRunbookDocsReport -Status 'failed' -ExitCode $testExitCode -DiscoveredTestCount $discovery.Count
        exit $testExitCode
    }

    $verification = Test-BehavioralTrxGateResult `
        -TrxPath $trxPath `
        -ExpectedClasses @($testClass) `
        -DiscoveredTests $discovery.DiscoveredTests `
        -DiscoveryMode 'test-case' `
        -RunnerExitCode $testExitCode `
        -GatePrefix 'ADR-RUNBOOK-DOCS'
    if (-not $verification.Passed) {
        Write-AdrRunbookDocsReport `
            -Status 'failed' `
            -ExitCode 1 `
            -DiscoveredTestCount $verification.DiscoveredCount `
            -ExecutedTestCount $verification.ExecutedCount `
            -PassedTestCount $verification.PassedCount
        Write-Error $verification.Message
        exit 1
    }

    Write-Host "Verified $($verification.PassedCount) discovered test case(s) in $testClass."
    Write-AdrRunbookDocsReport `
        -Status 'passed' `
        -DiscoveredTestCount $verification.DiscoveredCount `
        -ExecutedTestCount $verification.ExecutedCount `
        -PassedTestCount $verification.PassedCount
}
finally {
    if ($pushed) {
        Pop-Location
    }
    if ($null -ne $trxDirectory) {
        Remove-Item -LiteralPath $trxDirectory -Recurse -Force
    }
}
