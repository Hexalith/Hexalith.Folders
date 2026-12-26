#Requires -Version 7

param(
    [Alias('NoRestore')]
    [switch]$SkipRestoreBuild,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [Alias('ReportPath')]
    [string]$OutputPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Error 'SECURITY-REDACTION-CI-PREREQUISITE-DRIFT: dotnet SDK not found on PATH. Install .NET SDK per global.json before running the security redaction CI gate.'
    exit 1
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $scriptRoot 'behavioral-trx-gate-helpers.ps1')

$toolsParent = Join-Path $scriptRoot '..'
$repositoryRoot = (Resolve-Path (Join-Path $toolsParent '..')).ProviderPath
$reportTarget = Resolve-GateReportTarget `
    -RepositoryRoot $repositoryRoot `
    -DefaultRelativePath '_bmad-output/gates/security-redaction-ci/latest.json' `
    -OutputPath $OutputPath
$reportDirectory = $reportTarget.Directory
$reportPath = $reportTarget.FullPath
$reportPathMetadata = $reportTarget.ReportPathMetadata
$pushed = $false
$trxDirectory = $null
$results = @()
$testProject = 'tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj'

$testGates = @(
    [ordered]@{
        category = 'sentinel-and-redaction-channels'
        project_path = $testProject
        test_class = 'Hexalith.Folders.Contracts.Tests.OpenApi.SafetyInvariantGateTests'
        artifact_paths = @(
            'tests/fixtures/audit-leakage-corpus.json',
            'tests/fixtures/safety-channel-inventory.json',
            'tests/fixtures/quarantine/safety-negative-controls.json',
            'src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml',
            'src/Hexalith.Folders.Client/Generated',
            'docs/contract/safety-invariant-ci-gates.md',
            'tests/tools/run-safety-invariant-gates.ps1'
        )
    },
    [ordered]@{
        category = 'forbidden-field-diagnostics'
        project_path = $testProject
        test_class = 'Hexalith.Folders.Contracts.Tests.OpenApi.AuditOpsConsoleContractGroupTests'
        artifact_paths = @(
            'src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v1.yaml',
            'tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs'
        )
    },
    [ordered]@{
        category = 'tenant-cache-key-and-governance'
        project_path = $testProject
        test_class = 'Hexalith.Folders.Contracts.Tests.OpenApi.GovernanceCompletenessGateTests'
        artifact_paths = @(
            'tests/fixtures/cache-key-exceptions.yaml',
            'docs/contract/governance-and-completeness-ci-gates.md',
            'tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs'
        )
    }
)

$requiredInputs = @(
    'tests/fixtures/audit-leakage-corpus.json',
    'tests/fixtures/safety-channel-inventory.json',
    'tests/fixtures/quarantine/safety-negative-controls.json',
    'tests/fixtures/cache-key-exceptions.yaml',
    'docs/contract/safety-invariant-ci-gates.md',
    'docs/contract/governance-and-completeness-ci-gates.md',
    'tests/Hexalith.Folders.Contracts.Tests/OpenApi/SafetyInvariantGateTests.cs',
    'tests/Hexalith.Folders.Contracts.Tests/OpenApi/GovernanceCompletenessGateTests.cs',
    'tests/Hexalith.Folders.Contracts.Tests/OpenApi/AuditOpsConsoleContractGroupTests.cs'
)

function Write-SecurityRedactionReport {
    param(
        [Parameter(Mandatory = $true)][string]$Status,
        [AllowEmptyCollection()]
        [Parameter(Mandatory = $true)][array]$Results
    )

    [ordered]@{
        gate = 'security-redaction-ci'
        status = $Status
        report_path = $reportPathMetadata
        diagnostic_policy = 'metadata-only'
        categories = @($testGates | ForEach-Object { $_.category })
        test_gates = $testGates
        results = $Results
    } | ConvertTo-Json -Depth 8 | Set-Content -Path $reportPath -Encoding utf8NoBOM
}

function Assert-RequiredInput {
    param(
        [Parameter(Mandatory = $true)][string]$RelativePath
    )

    if (-not (Test-Path (Join-Path $repositoryRoot $RelativePath))) {
        Write-SecurityRedactionReport -Status 'failed' -Results $script:results
        Write-Error "SECURITY-REDACTION-CI-PREREQUISITE-DRIFT: missing repository artifact path=$RelativePath"
        exit 1
    }
}

function Assert-TestAssembly {
    $testAssembly = Join-Path $repositoryRoot "tests/Hexalith.Folders.Contracts.Tests/bin/$Configuration/net11.0/Hexalith.Folders.Contracts.Tests.dll"

    if (-not (Test-Path $testAssembly)) {
        Write-SecurityRedactionReport -Status 'failed' -Results $script:results
        Write-Error "SECURITY-REDACTION-CI-PREREQUISITE-DRIFT: test assembly missing for project path=$testProject configuration=$Configuration"
        exit 1
    }
}

function Invoke-SecurityRedactionGate {
    param(
        [Parameter(Mandatory = $true)]$Gate
    )

    $testClass = [string]$Gate.test_class
    Write-Host "SECURITY-REDACTION-CI category=$($Gate.category) project=$($Gate.project_path) class=$testClass"

    $discoveryOutput = dotnet test --project $Gate.project_path --configuration $Configuration --no-build `
        --filter-class $testClass --list-tests 2>&1
    $discoveryExitCode = $LASTEXITCODE
    $discovery = Parse-MtpDiscoveredTests `
        -CommandOutput $discoveryOutput `
        -CommandExitCode $discoveryExitCode `
        -ExpectedClasses @($testClass) `
        -GatePrefix 'SECURITY-REDACTION-CI'

    if (-not $discovery.Passed) {
        $script:results += [ordered]@{
            category = $Gate.category
            project_path = $Gate.project_path
            test_class = $testClass
            artifact_paths = $Gate.artifact_paths
            discovered_test_count = 0
            executed_test_count = 0
            passed_test_count = 0
            status = 'failed'
            exit_code = 1
        }
        Write-SecurityRedactionReport -Status 'failed' -Results $script:results
        Write-Error $discovery.Message
        exit 1
    }

    $trxName = "$($Gate.category).trx"
    $trxPath = Join-Path $trxDirectory $trxName
    dotnet test --project $Gate.project_path --configuration $Configuration --no-build `
        --filter-class $testClass --results-directory $trxDirectory `
        --report-xunit-trx --report-xunit-trx-filename $trxName 2>&1 | Out-Null
    $testExitCode = $LASTEXITCODE

    $verification = Test-BehavioralTrxGateResult `
        -TrxPath $trxPath `
        -ExpectedClasses @($testClass) `
        -DiscoveredTests $discovery.DiscoveredTests `
        -DiscoveryMode 'test-case' `
        -RunnerExitCode $testExitCode `
        -GatePrefix 'SECURITY-REDACTION-CI'

    $exitCode = if ($verification.Passed) { 0 } elseif ($testExitCode -ne 0) { $testExitCode } else { 1 }
    $status = if ($verification.Passed) { 'passed' } else { 'failed' }
    $script:results += [ordered]@{
        category = $Gate.category
        project_path = $Gate.project_path
        test_class = $testClass
        artifact_paths = $Gate.artifact_paths
        discovered_test_count = $verification.DiscoveredCount
        executed_test_count = $verification.ExecutedCount
        passed_test_count = $verification.PassedCount
        status = $status
        exit_code = $exitCode
    }
    Write-SecurityRedactionReport -Status $status -Results $script:results

    if (-not $verification.Passed) {
        Write-Error $verification.Message
        exit $exitCode
    }

    Write-Host "SECURITY-REDACTION-CI category=$($Gate.category) status=passed verified=$($verification.PassedCount)"
}

try {
    Push-Location $repositoryRoot
    $pushed = $true

    New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
    Write-SecurityRedactionReport -Status 'discovered' -Results $results

    foreach ($input in $requiredInputs) {
        Assert-RequiredInput -RelativePath $input
    }

    if (-not $SkipRestoreBuild) {
        $dependencyArguments = if ($Configuration -eq 'Release') {
            @('-p:UseNuGetDeps=true')
        }
        else {
            @('-p:UseHexalithProjectReferences=true', '-p:UseNuGetDeps=false')
        }
        dotnet build $testProject --configuration $Configuration -m:1 @dependencyArguments
        if ($LASTEXITCODE -ne 0) {
            Write-SecurityRedactionReport -Status 'failed' -Results $results
            exit $LASTEXITCODE
        }
    }

    Assert-TestAssembly
    $trxDirectory = [IO.Directory]::CreateTempSubdirectory('folders-security-redaction-').FullName

    foreach ($gate in $testGates) {
        Invoke-SecurityRedactionGate -Gate $gate
    }

    Write-SecurityRedactionReport -Status 'passed' -Results $results
}
finally {
    if ($pushed) {
        Pop-Location
    }
    if ($null -ne $trxDirectory) {
        Remove-Item -LiteralPath $trxDirectory -Recurse -Force
    }
}
