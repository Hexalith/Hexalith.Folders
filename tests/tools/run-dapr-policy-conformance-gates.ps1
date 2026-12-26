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
    Write-Error 'DAPR-POLICY-PREREQUISITE-DRIFT: dotnet SDK not found on PATH. Install .NET SDK per global.json before running the Dapr policy conformance gate.'
    exit 1
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $scriptRoot 'behavioral-trx-gate-helpers.ps1')

$toolsParent = Join-Path $scriptRoot '..'
$repositoryRoot = (Resolve-Path (Join-Path $toolsParent '..')).ProviderPath
$reportTarget = Resolve-GateReportTarget `
    -RepositoryRoot $repositoryRoot `
    -DefaultRelativePath '_bmad-output/gates/dapr-policy-conformance/latest.json' `
    -OutputPath $OutputPath
$reportDirectory = $reportTarget.Directory
$reportPath = $reportTarget.FullPath
$reportPathMetadata = $reportTarget.ReportPathMetadata
$pushed = $false
$trxDirectory = $null
$testProject = 'tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj'
$testClass = 'Hexalith.Folders.Contracts.Tests.OpenApi.DaprPolicyConformance.DaprPolicyConformanceTests'

function Write-DaprPolicyConformanceReport {
    param(
        [Parameter(Mandatory = $true)][string]$Status,
        [int]$ExitCode = 0,
        [int]$DiscoveredTestCount = 0,
        [int]$ExecutedTestCount = 0,
        [int]$PassedTestCount = 0
    )

    [ordered]@{
        gate = 'dapr-policy-conformance'
        status = $Status
        exit_code = $ExitCode
        canonical_inputs = @(
            'deploy/dapr/production/accesscontrol.yaml',
            'deploy/dapr/production/daprsystem.yaml',
            'deploy/dapr/production/pubsub.yaml',
            'deploy/dapr/production/sidecar-config-bindings.yaml',
            'tests/fixtures/dapr-policy-conformance.yaml'
        )
        test_project = 'tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj'
        report_path = $reportPathMetadata
        diagnostic_policy = 'metadata-only'
        discovered_test_count = $DiscoveredTestCount
        executed_test_count = $ExecutedTestCount
        passed_test_count = $PassedTestCount
        live_dapr_kind_gate = 'reference_pending_story_7_8'
    } | ConvertTo-Json -Depth 5 | Set-Content -Path $reportPath -Encoding utf8NoBOM
}

try {
    Push-Location $repositoryRoot
    $pushed = $true

    New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
    Write-DaprPolicyConformanceReport -Status 'discovered'

    if (-not $SkipRestoreBuild) {
        $dependencyArguments = if ($Configuration -eq 'Release') {
            @('-p:UseNuGetDeps=true')
        }
        else {
            @('-p:UseHexalithProjectReferences=true', '-p:UseNuGetDeps=false')
        }
        dotnet build $testProject --configuration $Configuration -m:1 @dependencyArguments
        if ($LASTEXITCODE -ne 0) {
            Write-DaprPolicyConformanceReport -Status 'failed' -ExitCode $LASTEXITCODE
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
        -GatePrefix 'DAPR-POLICY'
    if (-not $discovery.Passed) {
        Write-DaprPolicyConformanceReport -Status 'failed' -ExitCode 1
        Write-Error $discovery.Message
        exit 1
    }

    $trxName = 'dapr-policy-conformance.trx'
    $trxDirectory = [IO.Directory]::CreateTempSubdirectory('folders-conformance-').FullName
    $trxPath = Join-Path $trxDirectory $trxName

    dotnet test --project $testProject --configuration $Configuration --no-build `
        --filter-class $testClass --results-directory $trxDirectory `
        --report-xunit-trx --report-xunit-trx-filename $trxName 2>&1 | Out-Null
    $testExitCode = $LASTEXITCODE
    if ($testExitCode -ne 0) {
        Write-Host "The conformance test runner exited with code $testExitCode."
        Write-DaprPolicyConformanceReport -Status 'failed' -ExitCode $testExitCode -DiscoveredTestCount $discovery.Count
        exit $testExitCode
    }

    $verification = Test-BehavioralTrxGateResult `
        -TrxPath $trxPath `
        -ExpectedClasses @($testClass) `
        -DiscoveredTests $discovery.DiscoveredTests `
        -DiscoveryMode 'test-case' `
        -RunnerExitCode $testExitCode `
        -GatePrefix 'DAPR-POLICY'
    if (-not $verification.Passed) {
        Write-DaprPolicyConformanceReport `
            -Status 'failed' `
            -ExitCode 1 `
            -DiscoveredTestCount $verification.DiscoveredCount `
            -ExecutedTestCount $verification.ExecutedCount `
            -PassedTestCount $verification.PassedCount
        Write-Error $verification.Message
        exit 1
    }

    Write-Host "Verified $($verification.PassedCount) discovered test case(s) in $testClass."
    Write-DaprPolicyConformanceReport `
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
