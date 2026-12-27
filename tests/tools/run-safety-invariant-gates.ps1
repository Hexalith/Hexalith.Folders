param(
    [Alias('NoRestore')]
    [switch]$SkipRestoreBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Error 'SAFETY-PREREQUISITE-DRIFT: dotnet SDK not found on PATH. Install .NET SDK per global.json before running the safety invariant gate.'
    exit 1
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$toolsParent = Join-Path $scriptRoot '..'
$repositoryRoot = (Resolve-Path (Join-Path $toolsParent '..')).ProviderPath
$reportDirectory = Join-Path $repositoryRoot '_bmad-output/gates/safety-invariants'
$reportPath = Join-Path $reportDirectory 'latest.json'
$testAssembly = Join-Path $repositoryRoot 'tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll'
$testDirectory = Split-Path -Parent $testAssembly
$pushed = $false

function Write-SafetyReport {
    param(
        [Parameter(Mandatory = $true)][string]$Status,
        [int]$ExitCode = 0
    )

    [ordered]@{
        gate = 'safety-invariants'
        status = $Status
        exit_code = $ExitCode
        report_path = '_bmad-output/gates/safety-invariants/latest.json'
        diagnostic_policy = 'metadata-only'
        validation_class = 'Hexalith.Folders.Contracts.Tests.OpenApi.SafetyInvariantGateTests'
    } | ConvertTo-Json -Depth 5 | Set-Content -Path $reportPath -Encoding utf8NoBOM
}

function Invoke-SafetyTests {
    $output = & dotnet $testAssembly -noLogo -noColor -class Hexalith.Folders.Contracts.Tests.OpenApi.SafetyInvariantGateTests 2>&1
    $exitCode = $LASTEXITCODE
    $output | ForEach-Object { Write-Host $_ }
    if ($exitCode -eq 0 -and -not (($output -join [Environment]::NewLine) -match 'Total:\s+[1-9]\d*')) {
        Write-Host 'SAFETY-PREREQUISITE-DRIFT: safety test selection executed zero tests.'
        return 1
    }

    return $exitCode
}

try {
    Push-Location $repositoryRoot
    $pushed = $true

    New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
    Write-SafetyReport -Status 'discovered'

    if (-not (Get-Command python3 -ErrorAction SilentlyContinue)) {
        Write-Host 'SAFETY-PREREQUISITE-DRIFT: python3 not found on PATH. Install Python 3 before running the safety invariant gate.'
        Write-SafetyReport -Status 'prerequisite_drift' -ExitCode 1
        exit 1
    }

    if (-not $SkipRestoreBuild) {
        dotnet restore Hexalith.Folders.CI.slnx -p:Configuration=Release -p:UseNuGetDeps=true
        if ($LASTEXITCODE -ne 0) {
            Write-SafetyReport -Status 'failed' -ExitCode $LASTEXITCODE
            exit $LASTEXITCODE
        }

        dotnet build Hexalith.Folders.CI.slnx --configuration Release -p:UseNuGetDeps=true --no-restore -warnaserror
        if ($LASTEXITCODE -ne 0) {
            Write-SafetyReport -Status 'failed' -ExitCode $LASTEXITCODE
            exit $LASTEXITCODE
        }
    }
    $requiredTestFiles = @(
        'Hexalith.Folders.Contracts.Tests.dll'
        'Hexalith.Folders.Contracts.Tests.deps.json'
        'Hexalith.Folders.Contracts.Tests.runtimeconfig.json'
        'Hexalith.Folders.Contracts.dll'
        'Hexalith.Folders.Aspire.dll'
        'Hexalith.Folders.Testing.dll'
    )
    foreach ($file in $requiredTestFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $testDirectory $file) -PathType Leaf)) {
            Write-Host "SAFETY-PREREQUISITE-DRIFT: missing test prerequisite $file. Build the Release test project before running this gate."
            Write-SafetyReport -Status 'prerequisite_drift' -ExitCode 1
            exit 1
        }
    }

    # Exercise runtime behavior independently of the contract inventory's frozen test count.
    $runtimeChecks = [ordered]@{
        'Server.Tests' = @('Security.ContentNeutralizationTests', 'Security.IngressLimitTests', 'Pd10V2RequestFolderAuthorizationTests')
        'Tests' = @('Providers.ProviderRateLimitChaosTests', 'Providers.GitHub.OctokitGitHubApiClientTests',
            'Providers.GitHub.GitHubProviderTests',
            'Providers.Forgejo.ForgejoHttpApiClientTests', 'Providers.Shared.ProviderEgressRegistrationTests', 'Observability.FolderAuditObservationTests',
            'Aggregates.Folder.WorkspacePathPolicyValidatorTests', 'Providers.Forgejo.ForgejoSmartHttpGitTransportTests')
        'UI.Tests' = @('RedactedFieldTests', 'SafeCopyIdTests', 'UiSecurityHardeningTests', 'FolderDetailPageTests', 'ConsoleErrorPresenterTests', 'ConsoleErrorPanelTests')
        'Client.Tests' = @('FoldersClientRegistrationTests', 'WorkspaceFileStreamUploadTests', 'FileUploadConvenienceTests')
        'Workers.Tests' = @('ConfidentialIndexEgressAndProviderHandoffTests', 'SemanticIndexingProcessManagerTests')
        'Cli.Tests' = @('AdapterCoreCompatibilityTests', 'FileUploadTransportTests')
        'Mcp.Tests' = @('AdapterCoreCompatibilityTests')
    }
    foreach ($suite in $runtimeChecks.Keys) {
        $project = "Hexalith.Folders.$suite"
        $runtimeAssembly = Join-Path $repositoryRoot "tests/$project/bin/Release/net11.0/$project.dll"
        if (-not (Test-Path -LiteralPath $runtimeAssembly -PathType Leaf)) {
            Write-Host "SAFETY-PREREQUISITE-DRIFT: missing runtime safety test prerequisite $project.dll. Build the Release test projects before running this gate."
            Write-SafetyReport -Status 'prerequisite_drift' -ExitCode 1
            exit 1
        }
    }

    $testExitCode = Invoke-SafetyTests
    if ($testExitCode -ne 0) {
        Write-SafetyReport -Status 'failed' -ExitCode $testExitCode
        exit $testExitCode
    }

    foreach ($suite in $runtimeChecks.Keys) {
        $project = "Hexalith.Folders.$suite"
        foreach ($class in $runtimeChecks[$suite]) {
            $output = & dotnet "tests/$project/bin/Release/net11.0/$project.dll" -noLogo -noColor -class "$project.$class" 2>&1
            if ($LASTEXITCODE -ne 0 -or ($output -join ' ') -notmatch 'Total:\s+[1-9]\d*') {
                Write-SafetyReport -Status 'failed' -ExitCode 1
                throw "Runtime safety gate failed or ran no tests for $class"
            }
        }
    }

    & python3 (Join-Path $scriptRoot 'verify-ingress-hosts.py')
    if ($LASTEXITCODE -ne 0) {
        Write-SafetyReport -Status 'failed' -ExitCode $LASTEXITCODE
        exit $LASTEXITCODE
    }

    Write-SafetyReport -Status 'passed'
}
finally {
    if ($pushed) {
        Pop-Location
    }
}
