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
    Write-Error 'CONSUMER-DOCS-PREREQUISITE-DRIFT: dotnet SDK not found on PATH. Install .NET SDK per global.json before running the consumer docs gate.'
    exit 1
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $scriptRoot 'behavioral-trx-gate-helpers.ps1')

$toolsParent = Join-Path $scriptRoot '..'
$repositoryRoot = (Resolve-Path (Join-Path $toolsParent '..')).ProviderPath
$reportTarget = Resolve-GateReportTarget `
    -RepositoryRoot $repositoryRoot `
    -DefaultRelativePath '_bmad-output/gates/consumer-docs/latest.json' `
    -OutputPath $OutputPath
$reportDirectory = $reportTarget.Directory
$reportPath = $reportTarget.FullPath
$reportPathMetadata = $reportTarget.ReportPathMetadata
$pushed = $false
$trxDirectory = $null
$testProject = 'tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj'
$testClass = 'Hexalith.Folders.Contracts.Tests.Deployment.ConsumerDocsConformanceTests'

function Write-ConsumerDocsReport {
    param(
        [Parameter(Mandatory = $true)][string]$Status,
        [int]$ExitCode = 0,
        [int]$DiscoveredTestCount = 0,
        [int]$ExecutedTestCount = 0,
        [int]$PassedTestCount = 0
    )

    [ordered]@{
        gate = 'consumer-docs'
        status = $Status
        exit_code = $ExitCode
        diagnostic_policy = 'metadata-only'
        report_path = $reportPathMetadata
        test_project = 'tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj'
        discovered_test_count = $DiscoveredTestCount
        executed_test_count = $ExecutedTestCount
        passed_test_count = $PassedTestCount
        canonical_inputs = @(
            'src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml',
            'tests/fixtures/parity-contract.yaml',
            'src/Hexalith.Folders.Cli/FoldersExitCodes.cs',
            'tests/fixtures/pattern-example-manifest.yaml'
        )
        surfaces = @(
            [ordered]@{ surface = 'openapi-reference'; doc = 'docs/sdk/api-reference.md'; assertion = 'operation-and-tag-inventory-equals-spine' },
            [ordered]@{ surface = 'sdk-quickstart'; doc = 'docs/sdk/quickstart.md'; assertion = 'metadata-only' },
            [ordered]@{ surface = 'cli-reference'; doc = 'docs/sdk/cli-reference.md'; assertion = 'exit-code-rows-equal-foldersexitcodes' },
            [ordered]@{ surface = 'mcp-reference'; doc = 'docs/sdk/mcp-reference.md'; assertion = 'tools-resources-and-failure-kind-catalog-equal-source' },
            [ordered]@{ surface = 'authentication'; doc = 'docs/sdk/authentication.md'; assertion = 'metadata-only-invalid-issuers-only' },
            [ordered]@{ surface = 'lifecycle-diagrams'; doc = 'docs/diagrams'; assertion = 'c6-traceable-metadata-only' },
            [ordered]@{ surface = 'examples-validation'; doc = 'tests/tools/pattern-examples'; assertion = 'compilable-example-and-hermetic-sample-tests' }
        )
        # Live doc-site rendering and external Redoc HTML generation live outside this hermetic PR gate.
        live_doc_render_smoke = [ordered]@{
            status = 'reference_pending_external_tooling'
            severity = 'warning'
            owner = 'Release Readiness'
            command_shape = 'pwsh ./tests/tools/run-consumer-docs-gates.ps1'
            evidence_path = '_bmad-output/gates/consumer-docs/latest.json'
            follow_up_boundary = 'metadata-only intent only; no live endpoints, tokens, or rendered HTML in CI'
        }
    } | ConvertTo-Json -Depth 6 | Set-Content -Path $reportPath -Encoding utf8NoBOM
}

try {
    Push-Location $repositoryRoot
    $pushed = $true

    New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
    Write-ConsumerDocsReport -Status 'discovered'

    if (-not $SkipRestoreBuild) {
        $dependencyArguments = if ($Configuration -eq 'Release') {
            @('-p:UseNuGetDeps=true')
        }
        else {
            @('-p:UseHexalithProjectReferences=true', '-p:UseNuGetDeps=false')
        }
        dotnet build $testProject --configuration $Configuration -m:1 @dependencyArguments
        if ($LASTEXITCODE -ne 0) {
            Write-ConsumerDocsReport -Status 'failed' -ExitCode $LASTEXITCODE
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
        -GatePrefix 'CONSUMER-DOCS'
    if (-not $discovery.Passed) {
        Write-ConsumerDocsReport -Status 'failed' -ExitCode 1
        Write-Error $discovery.Message
        exit 1
    }

    $trxName = 'consumer-docs-conformance.trx'
    $trxDirectory = [IO.Directory]::CreateTempSubdirectory('folders-conformance-').FullName
    $trxPath = Join-Path $trxDirectory $trxName

    dotnet test --project $testProject --configuration $Configuration --no-build `
        --filter-class $testClass --results-directory $trxDirectory `
        --report-xunit-trx --report-xunit-trx-filename $trxName 2>&1 | Out-Null
    $testExitCode = $LASTEXITCODE
    if ($testExitCode -ne 0) {
        Write-Host "The conformance test runner exited with code $testExitCode."
        Write-ConsumerDocsReport -Status 'failed' -ExitCode $testExitCode -DiscoveredTestCount $discovery.Count
        exit $testExitCode
    }

    $verification = Test-BehavioralTrxGateResult `
        -TrxPath $trxPath `
        -ExpectedClasses @($testClass) `
        -DiscoveredTests $discovery.DiscoveredTests `
        -DiscoveryMode 'test-case' `
        -RunnerExitCode $testExitCode `
        -GatePrefix 'CONSUMER-DOCS'
    if (-not $verification.Passed) {
        Write-ConsumerDocsReport `
            -Status 'failed' `
            -ExitCode 1 `
            -DiscoveredTestCount $verification.DiscoveredCount `
            -ExecutedTestCount $verification.ExecutedCount `
            -PassedTestCount $verification.PassedCount
        Write-Error $verification.Message
        exit 1
    }

    Write-Host "Verified $($verification.PassedCount) discovered test case(s) in $testClass."
    Write-ConsumerDocsReport `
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
