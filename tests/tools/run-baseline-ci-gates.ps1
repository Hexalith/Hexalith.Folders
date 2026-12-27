#Requires -Version 7

param(
    [Alias('NoRestore')]
    [switch]$SkipRestoreBuild,
    [switch]$VerifyReportFreshness,
    [switch]$InvalidateStaleReport,
    [string]$RepositoryRootOverride = '',
    [Alias('OutputPath')]
    [string]$ReportPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if ($InvalidateStaleReport -and -not $VerifyReportFreshness) {
    Write-Host 'BASELINE-CI error reason=invalid-arguments detail=InvalidateStaleReport-requires-VerifyReportFreshness'
    exit 2
}

if (-not $VerifyReportFreshness -and -not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Error 'BASELINE-CI-PREREQUISITE-DRIFT: dotnet SDK not found on PATH. Install .NET SDK per global.json before running the baseline CI gate.'
    exit 1
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $scriptRoot 'behavioral-trx-gate-helpers.ps1')
$toolsParent = Join-Path $scriptRoot '..'
$repositoryRoot = if ([string]::IsNullOrWhiteSpace($RepositoryRootOverride)) {
    (Resolve-Path (Join-Path $toolsParent '..')).ProviderPath
}
else {
    (Resolve-Path -LiteralPath $RepositoryRootOverride).ProviderPath
}
$reportDirectory = Join-Path $repositoryRoot '_bmad-output/gates/baseline-ci'
$defaultReportPathMetadata = '_bmad-output/gates/baseline-ci/latest.json'
if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $resolvedReportPath = Join-Path $reportDirectory 'latest.json'
    $reportPathMetadata = $defaultReportPathMetadata
}
else {
    $resolvedReportPath = if ([System.IO.Path]::IsPathRooted($ReportPath)) {
        [System.IO.Path]::GetFullPath($ReportPath)
    }
    else {
        [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot $ReportPath))
    }
    $reportDirectory = Split-Path -Parent $resolvedReportPath
    $relativeReportPath = [System.IO.Path]::GetRelativePath($repositoryRoot, $resolvedReportPath).Replace('\', '/')
    if ($relativeReportPath.StartsWith('..', [System.StringComparison]::Ordinal) -or [System.IO.Path]::IsPathRooted($relativeReportPath)) {
        $reportPathMetadata = [System.IO.Path]::GetFileName($resolvedReportPath)
    }
    else {
        $reportPathMetadata = $relativeReportPath
    }
}
$pushed = $false
$results = @()
$script:sourceState = $null

$sourceStateDirectories = @('src', 'tests', 'samples', '.github', 'docs', 'deploy', 'scripts')
$sourceStateRootFiles = @(
    'Hexalith.Folders.CI.slnx',
    'Hexalith.Folders.slnx',
    'Directory.Build.props',
    'Directory.Build.targets',
    'Directory.Packages.props',
    'global.json',
    'nuget.config',
    '.editorconfig',
    '.gitmodules',
    'references/Hexalith.Builds/Props/Directory.Packages.props'
)
$sourceStateExcludedDirectoryNames = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($excludedDir in @('bin', 'obj', 'TestResults', '.git', '.vs', 'node_modules', '__pycache__', '.pytest_cache')) {
    [void]$sourceStateExcludedDirectoryNames.Add($excludedDir)
}
$sourceStateExcludedExtensions = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($excludedExt in @('.lscache', '.trx', '.pyc')) {
    [void]$sourceStateExcludedExtensions.Add($excludedExt)
}
$sourceStateInputDescriptors = @(
    'src/',
    'tests/',
    'samples/',
    '.github/',
    'docs/',
    'deploy/',
    'scripts/',
    'Hexalith.Folders.CI.slnx',
    'Hexalith.Folders.slnx',
    'Directory.Build.props',
    'Directory.Build.targets',
    'Directory.Packages.props',
    'global.json',
    'nuget.config',
    '.editorconfig',
    '.gitmodules',
    'references/Hexalith.Builds/Props/Directory.Packages.props'
)
$sourceStateExcludedDescriptors = @(
    '_bmad-output/gates/**',
    '**/bin/**',
    '**/obj/**',
    '**/TestResults/**',
    '**/__pycache__/**',
    '**/.pytest_cache/**',
    '**/*.lscache',
    '**/*.trx',
    '**/*.pyc'
)

$unitTestProjects = @(
    [ordered]@{
        project_path = 'tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj'
        # Story 8.5 AC4 (realizing the 7.18 AC6 "no fail-open selection" principle): the obsolete exclusion that hid
        # the two provider-boundary guards (OctokitReferencesStayInsideGitHubProviderBoundary,
        # ProviderAbstractionsShouldNotReferenceOutOfScopeRuntimeOrAdapterDependencies) is removed. Both are green at
        # HEAD (re-scoped by 174d634: Octokit is allow-listed composition-root DI per architecture A-6; the
        # Abstractions folder has no Dapr per S-5), so the baseline lane now runs the full Folders.Tests project and
        # CI proves the guards rather than masking them.
        runner_arguments = @()
    },
    [ordered]@{
        project_path = 'tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj'
        # Deployment governance stays in this hermetic lane; deeper contract/parity classes run in focused gates.
        # Each class is invoked independently so a renamed or removed selector cannot be hidden by another class.
        runner_classes = @(
            'Hexalith.Folders.Contracts.Tests.ContractsSmokeTests',
            'Hexalith.Folders.Contracts.Tests.Deployment.ReleasePackageConformanceTests',
            'Hexalith.Folders.Contracts.Tests.Deployment.RetentionAndTenantDeletionConformanceTests',
            'Hexalith.Folders.Contracts.Tests.Deployment.ProductionObservabilityConformanceTests',
            'Hexalith.Folders.Contracts.Tests.Deployment.ConsumerDocsConformanceTests',
            'Hexalith.Folders.Contracts.Tests.Deployment.OperationsAuditDocsConformanceTests',
            'Hexalith.Folders.Contracts.Tests.Deployment.ProviderErrorDocsConformanceTests',
            'Hexalith.Folders.Contracts.Tests.Deployment.AdrRunbookDocsConformanceTests',
            'Hexalith.Folders.Contracts.Tests.Deployment.CapacityCalibrationConformanceTests',
            'Hexalith.Folders.Contracts.Tests.Deployment.CapacitySmokeCiWorkflowConformanceTests',
            'Hexalith.Folders.Contracts.Tests.Deployment.BehavioralGateVerificationTests'
        )
    },
    [ordered]@{
        project_path = 'tests/Hexalith.Folders.Client.Tests/Hexalith.Folders.Client.Tests.csproj'
        # Out-of-process regeneration is covered by the focused contract/parity gate.
        runner_arguments = @(
            '-method-', 'Hexalith.Folders.Client.Tests.ClientGenerationTests.GeneratedClientAndHelpersMatchIsolatedRegeneration',
            '-method-', 'Hexalith.Folders.Client.Tests.ClientGenerationTests.HelperGenerationTargetRegeneratesWhenContractSpineChanges'
        )
    },
    [ordered]@{
        project_path = 'tests/Hexalith.Folders.Cli.Tests/Hexalith.Folders.Cli.Tests.csproj'
        runner_arguments = @()
    },
    [ordered]@{
        project_path = 'tests/Hexalith.Folders.Mcp.Tests/Hexalith.Folders.Mcp.Tests.csproj'
        runner_arguments = @()
    },
    [ordered]@{
        project_path = 'tests/Hexalith.Folders.Testing.Tests/Hexalith.Folders.Testing.Tests.csproj'
        # Story 8.5 AC2 (realizing the 7.18 AC6 "no fail-open selection" principle): the obsolete exclusion that hid
        # the four governance/scaffold tests (FixtureContractTests.DeferredArtifactAreasCarryMachineCheckableOwnershipNotes,
        # ExitCriteriaDecisionArtifactTests.ExitCriteriaDecisionArtifactsExistWithRequiredDecisionShape, and the two
        # ScaffoldContractTests.{SolutionContainsOnlyCanonicalBuildableProjects,ProjectReferencesFollowAllowedDependencyDirection})
        # is removed. All four are green at HEAD (fixed by 174d634 scaffold split + 103fa18 governance docs), so the
        # baseline lane now runs the full Testing.Tests project (60/60) and CI proves them rather than masking them.
        runner_arguments = @()
    },
    [ordered]@{
        project_path = 'tests/Hexalith.Folders.UI.Tests/Hexalith.Folders.UI.Tests.csproj'
        runner_arguments = @()
    },
    [ordered]@{
        project_path = 'tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj'
        # Story 8.5 AC6 triage: the former TenantSubscriptionEndpointShould exclusion is RE-INCLUDED. The three
        # endpoint tests are green and hermetic — they start an in-process slim WebApplication bound to
        # 127.0.0.1:0 with an in-memory projection store and need NO Dapr sidecar (the earlier "needs a sidecar"
        # speculation is disproven: full Workers.Tests is 19/19 in ~300ms with no external dependency). Workers.Tests
        # runs in no other focused gate, so leaving them masked would hide green tests (the 7.18 AC6 anti-pattern).
        runner_arguments = @()
    },
    [ordered]@{
        project_path = 'tests/Hexalith.Folders.IntegrationTests/Hexalith.Folders.IntegrationTests.csproj'
        runner_arguments = @('-parallelMode', 'collections')
    },
    # Hermetic SDK lifecycle example tests (RecordingHandler, no AppHost/Dapr/network). Running them here
    # in PR CI satisfies the "examples ... validated by CI" clause for the consumer SDK quickstart/reference.
    [ordered]@{
        project_path = 'samples/Hexalith.Folders.Sample.Tests/Hexalith.Folders.Sample.Tests.csproj'
        runner_arguments = @()
    }
)

function Test-IsExcludedBaselineInputPath {
    param(
        [Parameter(Mandatory = $true)][string]$RelativePath
    )

    $normalized = $RelativePath.Replace('\', '/').Trim()
    while ($normalized.StartsWith('./', [System.StringComparison]::Ordinal)) {
        $normalized = $normalized.Substring(2)
    }

    if ([string]::IsNullOrWhiteSpace($normalized)) {
        return $true
    }

    if ($normalized.StartsWith('_bmad-output/gates/', [System.StringComparison]::OrdinalIgnoreCase)) {
        return $true
    }

    foreach ($segment in $normalized.Split('/', [System.StringSplitOptions]::RemoveEmptyEntries)) {
        if ($sourceStateExcludedDirectoryNames.Contains($segment)) {
            return $true
        }
    }

    $extension = [System.IO.Path]::GetExtension($normalized)
    if (-not [string]::IsNullOrEmpty($extension) -and $sourceStateExcludedExtensions.Contains($extension)) {
        return $true
    }

    return $false
}

function Get-DigestPrefix {
    param(
        [AllowEmptyString()]
        [AllowNull()]
        [string]$Digest
    )

    if (-not [string]::IsNullOrWhiteSpace($Digest) -and $Digest -match '^[0-9a-fA-F]{12,}$') {
        return $Digest.Substring(0, 12).ToLowerInvariant()
    }

    return 'none'
}

function Get-BaselineCiGitMetadata {
    param(
        [Parameter(Mandatory = $true)][string]$RootPath
    )

    if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
        return [ordered]@{
            git_available = $false
            commit_sha = 'unavailable'
            working_tree_clean = $null
        }
    }

    $resolvedRoot = [System.IO.Path]::GetFullPath($RootPath).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $topLevelRaw = (& git -C $resolvedRoot rev-parse --show-toplevel 2>$null | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($topLevelRaw)) {
        return [ordered]@{
            git_available = $false
            commit_sha = 'unavailable'
            working_tree_clean = $null
        }
    }

    $resolvedTopLevel = [System.IO.Path]::GetFullPath($topLevelRaw).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $pathComparison = if ($IsWindows) { [System.StringComparison]::OrdinalIgnoreCase } else { [System.StringComparison]::Ordinal }
    if (-not [string]::Equals($resolvedTopLevel, $resolvedRoot, $pathComparison)) {
        return [ordered]@{
            git_available = $false
            commit_sha = 'unavailable'
            working_tree_clean = $null
        }
    }

    $commitRaw = (& git -C $resolvedRoot rev-parse HEAD 2>$null | Out-String).Trim()
    $commitSha = if ($LASTEXITCODE -eq 0 -and $commitRaw -match '^[0-9a-fA-F]{40}$') {
        $commitRaw.ToLowerInvariant()
    }
    else {
        'unborn'
    }

    # Pass every checked directory and root file pathspec directly so uncommitted deletions of
    # tracked root files or directories are detected by git status rather than dropped by Test-Path.
    $checkedPathspecs = @($sourceStateDirectories) + @($sourceStateRootFiles)

    $workingTreeClean = $true
    if ($checkedPathspecs.Count -gt 0) {
        $statusLines = @(& git -C $resolvedRoot -c core.quotepath=false status --porcelain=v1 -uall -- @checkedPathspecs 2>$null)
        if ($LASTEXITCODE -ne 0) {
            $workingTreeClean = $false
        }
        else {
            foreach ($line in $statusLines) {
                if ([string]::IsNullOrWhiteSpace($line) -or $line.Length -lt 4) {
                    continue
                }

                $pathSpec = $line.Substring(3).Trim()
                $candidates = if ($pathSpec.Contains(' -> ', [System.StringComparison]::Ordinal)) {
                    $pathSpec -split ' -> '
                }
                else {
                    @($pathSpec)
                }

                foreach ($candidate in $candidates) {
                    $unquoted = $candidate.Trim('"')
                    if (-not (Test-IsExcludedBaselineInputPath -RelativePath $unquoted)) {
                        $workingTreeClean = $false
                        break
                    }
                }

                if (-not $workingTreeClean) {
                    break
                }
            }
        }
    }

    return [ordered]@{
        git_available = $true
        commit_sha = $commitSha
        working_tree_clean = $workingTreeClean
    }
}

function Test-IsReparsePointPath {
    param(
        [Parameter(Mandatory = $true)][string]$FullPath
    )

    $item = Get-Item -LiteralPath $FullPath -Force -ErrorAction SilentlyContinue
    if ($null -eq $item) {
        return $false
    }

    return (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) -or (-not [string]::IsNullOrEmpty($item.LinkTarget))
}

function Get-BaselineCiSourceState {
    param(
        [Parameter(Mandatory = $true)][string]$RootPath
    )

    $resolvedRoot = [System.IO.Path]::GetFullPath($RootPath)
    $relativeFiles = [System.Collections.Generic.List[string]]::new()
    $symlinkDetected = $false

    foreach ($dirName in $sourceStateDirectories) {
        $dirPath = Join-Path $resolvedRoot $dirName
        if (Test-IsReparsePointPath -FullPath $dirPath) {
            $symlinkDetected = $true
            continue
        }

        if (-not (Test-Path -LiteralPath $dirPath -PathType Container)) {
            continue
        }

        $stack = [System.Collections.Generic.Stack[string]]::new()
        $stack.Push($dirPath)
        while ($stack.Count -gt 0) {
            $currentDir = $stack.Pop()
            foreach ($subDir in [System.IO.Directory]::EnumerateDirectories($currentDir)) {
                $name = [System.IO.Path]::GetFileName($subDir)
                if ($sourceStateExcludedDirectoryNames.Contains($name)) {
                    continue
                }

                $dirAttributes = [System.IO.File]::GetAttributes($subDir)
                if (($dirAttributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                    $symlinkDetected = $true
                    continue
                }

                $stack.Push($subDir)
            }

            foreach ($filePath in [System.IO.Directory]::EnumerateFiles($currentDir)) {
                $relative = [System.IO.Path]::GetRelativePath($resolvedRoot, $filePath).Replace('\', '/')
                if (Test-IsExcludedBaselineInputPath -RelativePath $relative) {
                    continue
                }

                $fileAttributes = [System.IO.File]::GetAttributes($filePath)
                if (($fileAttributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                    $symlinkDetected = $true
                    continue
                }

                $relativeFiles.Add($relative)
            }
        }
    }

    foreach ($rootFile in $sourceStateRootFiles) {
        $fullRootFile = Join-Path $resolvedRoot $rootFile
        if (Test-IsReparsePointPath -FullPath $fullRootFile) {
            $symlinkDetected = $true
            continue
        }

        if (-not (Test-Path -LiteralPath $fullRootFile -PathType Leaf)) {
            continue
        }

        $fileAttributes = [System.IO.File]::GetAttributes($fullRootFile)
        if (($fileAttributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            $symlinkDetected = $true
            continue
        }

        $relativeFiles.Add($rootFile)
    }

    $relativeFiles.Sort([System.StringComparer]::Ordinal)

    $manifest = [System.Text.StringBuilder]::new([Math]::Max(256, $relativeFiles.Count * 128))
    foreach ($relative in $relativeFiles) {
        $fullPath = Join-Path $resolvedRoot $relative
        $fileBytes = [System.IO.File]::ReadAllBytes($fullPath)
        $fileHash = [System.Convert]::ToHexStringLower([System.Security.Cryptography.SHA256]::HashData($fileBytes))
        [void]$manifest.Append($relative).Append([char]0).Append($fileHash).Append("`n")
    }

    $digestBytes = [System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes($manifest.ToString()))
    $digest = [System.Convert]::ToHexStringLower($digestBytes)
    $gitMetadata = Get-BaselineCiGitMetadata -RootPath $resolvedRoot

    return [ordered]@{
        algorithm = 'sha256'
        digest = $digest
        input_count = $relativeFiles.Count
        commit_sha = $gitMetadata.commit_sha
        working_tree_clean = $gitMetadata.working_tree_clean
        inputs = $sourceStateInputDescriptors
        excluded_paths = $sourceStateExcludedDescriptors
        symlink_detected = $symlinkDetected
    }
}

function Test-JsonObjectHasProperty {
    param(
        [Parameter(Mandatory = $true)][object]$Target,
        [Parameter(Mandatory = $true)][string]$PropertyName
    )

    if ($Target -is [System.Collections.IDictionary]) {
        return $Target.Contains($PropertyName)
    }

    return $null -ne $Target.PSObject -and $Target.PSObject.Properties.Match($PropertyName).Count -gt 0
}

function Test-BaselineCiReportFreshness {
    param(
        [Parameter(Mandatory = $true)][string]$ReportFilePath,
        [Parameter(Mandatory = $true)][System.Collections.IDictionary]$CurrentSourceState
    )

    $actualDigestPrefix = Get-DigestPrefix -Digest ([string]$CurrentSourceState['digest'])
    $actualInputCount = [int]$CurrentSourceState['input_count']

    $result = [ordered]@{
        report_exists = $false
        can_invalidate = $false
        recorded_status = 'missing'
        effective_status = 'stale'
        is_fresh = $false
        reason = 'report-missing'
        expected_digest_prefix = 'none'
        actual_digest_prefix = $actualDigestPrefix
        expected_input_count = $null
        actual_input_count = $actualInputCount
    }

    if (-not (Test-Path -LiteralPath $ReportFilePath -PathType Leaf)) {
        return $result
    }

    $result['report_exists'] = $true
    $report = $null
    try {
        $rawContent = [System.IO.File]::ReadAllText($ReportFilePath, [System.Text.Encoding]::UTF8)
        $report = $rawContent | ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        $result['recorded_status'] = 'unreadable'
        $result['reason'] = 'report-invalid-json'
        return $result
    }

    if ($null -eq $report -or $report -is [string] -or $report -is [System.Array] -or $report -is [ValueType]) {
        $result['recorded_status'] = 'unreadable'
        $result['reason'] = 'report-invalid-json'
        return $result
    }

    $result['can_invalidate'] = $true

    if (-not (Test-JsonObjectHasProperty -Target $report -PropertyName 'gate') -or ([string]$report.gate -cne 'baseline-ci')) {
        $result['recorded_status'] = 'invalid'
        $result['reason'] = 'invalid-gate-identity'
        return $result
    }

    $recordedStatus = if ((Test-JsonObjectHasProperty -Target $report -PropertyName 'status') -and ($report.status -is [string]) -and -not [string]::IsNullOrWhiteSpace($report.status)) {
        $report.status
    }
    else {
        'missing'
    }
    $result['recorded_status'] = $recordedStatus

    if ($recordedStatus -cne 'passed') {
        $result['effective_status'] = if ($recordedStatus -ceq 'stale') { 'stale' } else { $recordedStatus }
        $result['reason'] = if ($recordedStatus -ceq 'stale') { 'already-stale' } else { 'report-not-passed' }
        return $result
    }

    if (-not (Test-JsonObjectHasProperty -Target $report -PropertyName 'source_state') -or $null -eq $report.source_state -or $report.source_state -is [string] -or $report.source_state -is [System.Array] -or $report.source_state -is [ValueType]) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'missing-source-state'
        return $result
    }

    $recordedSourceState = $report.source_state

    if (-not (Test-JsonObjectHasProperty -Target $recordedSourceState -PropertyName 'algorithm') -or $recordedSourceState.algorithm -isnot [string] -or ($recordedSourceState.algorithm -cne 'sha256')) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'invalid-source-state-algorithm'
        return $result
    }

    $recordedDigest = if ((Test-JsonObjectHasProperty -Target $recordedSourceState -PropertyName 'digest') -and ($recordedSourceState.digest -is [string])) {
        $recordedSourceState.digest
    }
    else {
        ''
    }
    if (-not ($recordedDigest -cmatch '^[0-9a-f]{64}$')) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'invalid-source-state-digest'
        return $result
    }
    $result['expected_digest_prefix'] = Get-DigestPrefix -Digest $recordedDigest

    if (-not (Test-JsonObjectHasProperty -Target $recordedSourceState -PropertyName 'input_count')) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'invalid-source-state-input-count'
        return $result
    }

    $rawInputCount = $recordedSourceState.input_count
    if (-not ($rawInputCount -is [int] -or $rawInputCount -is [long]) -or [long]$rawInputCount -lt 1 -or [long]$rawInputCount -gt [int]::MaxValue) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'invalid-source-state-input-count'
        return $result
    }
    $expectedInputCount = [int]$rawInputCount
    $result['expected_input_count'] = $expectedInputCount

    if ($CurrentSourceState.Contains('symlink_detected') -and [bool]$CurrentSourceState['symlink_detected']) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'symlink-in-source-state'
        return $result
    }

    if ($actualInputCount -lt 1) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'empty-source-state'
        return $result
    }

    if ($recordedDigest -cne [string]$CurrentSourceState['digest']) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'source-digest-mismatch'
        return $result
    }

    if ($expectedInputCount -ne $actualInputCount) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'source-input-count-mismatch'
        return $result
    }

    if (-not (Test-JsonObjectHasProperty -Target $recordedSourceState -PropertyName 'working_tree_clean')) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'invalid-source-state-working-tree'
        return $result
    }

    $recordedWorkingTreeClean = $recordedSourceState.working_tree_clean
    $gitAvailable = ([string]$CurrentSourceState['commit_sha'] -cne 'unavailable')
    if ($recordedWorkingTreeClean -is [bool]) {
        if (-not $recordedWorkingTreeClean) {
            $result['effective_status'] = 'stale'
            $result['reason'] = 'dirty-report-working-tree'
            return $result
        }
    }
    elseif ($null -eq $recordedWorkingTreeClean) {
        if ($gitAvailable) {
            $result['effective_status'] = 'stale'
            $result['reason'] = 'invalid-source-state-working-tree'
            return $result
        }
    }
    else {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'invalid-source-state-working-tree'
        return $result
    }

    $currentWorkingTreeClean = $CurrentSourceState['working_tree_clean']
    if ($currentWorkingTreeClean -is [bool] -and -not $currentWorkingTreeClean) {
        $result['effective_status'] = 'stale'
        $result['reason'] = 'dirty-working-tree'
        return $result
    }

    $result['effective_status'] = 'passed'
    $result['is_fresh'] = $true
    $result['reason'] = 'fresh'
    return $result
}

function Set-BaselineCiReportStale {
    param(
        [Parameter(Mandatory = $true)][string]$ReportFilePath,
        [Parameter(Mandatory = $true)][System.Collections.IDictionary]$Evaluation
    )

    $rawContent = [System.IO.File]::ReadAllText($ReportFilePath, [System.Text.Encoding]::UTF8)
    $parsed = $rawContent | ConvertFrom-Json -AsHashtable -ErrorAction Stop
    $parsed['status'] = 'stale'
    $parsed['invalidation'] = [ordered]@{
        reason = $Evaluation['reason']
        expected_digest_prefix = $Evaluation['expected_digest_prefix']
        actual_digest_prefix = $Evaluation['actual_digest_prefix']
        expected_input_count = $Evaluation['expected_input_count']
        actual_input_count = $Evaluation['actual_input_count']
    }
    $parsed | ConvertTo-Json -Depth 8 | Set-Content -Path $ReportFilePath -Encoding utf8NoBOM
}

function Write-BaselineCiReport {
    param(
        [Parameter(Mandatory = $true)][string]$Status,
        [AllowEmptyCollection()]
        [Parameter(Mandatory = $true)][array]$Results,
        [System.Collections.IDictionary]$SourceState = $script:sourceState,
        [System.Collections.IDictionary]$Invalidation = $null
    )

    if ($null -ne $SourceState) {
        $SourceState = [ordered]@{
            algorithm = $SourceState['algorithm']
            digest = $SourceState['digest']
            input_count = $SourceState['input_count']
            commit_sha = $SourceState['commit_sha']
            working_tree_clean = $SourceState['working_tree_clean']
            inputs = $SourceState['inputs']
            excluded_paths = $SourceState['excluded_paths']
        }
    }

    $payload = [ordered]@{
        gate = 'baseline-ci'
        status = $Status
        report_path = $reportPathMetadata
        diagnostic_policy = 'metadata-only'
        solution = 'Hexalith.Folders.CI.slnx'
        source_state = $SourceState
        categories = @('dependency-mode', 'restore', 'build', 'format', 'lint', 'unit-tests', 'package-mode-restore', 'package-mode-build', 'package-mode-test')
        unit_test_projects = $unitTestProjects
        results = $Results
    }
    if ($null -ne $Invalidation) {
        $payload['invalidation'] = $Invalidation
    }

    $payload | ConvertTo-Json -Depth 8 | Set-Content -Path $resolvedReportPath -Encoding utf8NoBOM
}

function Invoke-BaselineCommand {
    param(
        [Parameter(Mandatory = $true)][string]$Category,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [string]$ProjectPath = ''
    )

    Write-Host "BASELINE-CI category=$Category project=$ProjectPath"
    & dotnet @Arguments
    $exitCode = $LASTEXITCODE
    $status = if ($exitCode -eq 0) { 'passed' } else { 'failed' }
    $script:results += [ordered]@{
        category = $Category
        project_path = $ProjectPath
        status = $status
        exit_code = $exitCode
    }
    Write-BaselineCiReport -Status $(if ($exitCode -eq 0) { 'in-progress' } else { 'failed' }) -Results $script:results

    if ($exitCode -ne 0) {
        exit $exitCode
    }
}

function Invoke-BaselineSelectedClass {
    param(
        [Parameter(Mandatory = $true)][string]$ProjectPath,
        [Parameter(Mandatory = $true)][string]$TestClass
    )

    $discovery = Get-MtpDiscoveredTests `
        -TestProject $ProjectPath `
        -Configuration 'Release' `
        -ExpectedClasses @($TestClass) `
        -GatePrefix 'BASELINE-CI'
    if (-not $discovery.Passed) {
        Write-Host "BASELINE-CI category=unit-tests project=$ProjectPath status=failed reason=$($discovery.Reason) selector=$TestClass"
        $script:results += [ordered]@{
            category = 'unit-tests'
            project_path = $ProjectPath
            selector = $TestClass
            status = 'failed'
            exit_code = 1
        }
        Write-BaselineCiReport -Status 'failed' -Results $script:results
        exit 1
    }

    $trxName = ($TestClass -replace '[^A-Za-z0-9_.-]', '_') + '.trx'
    $trxDirectory = [IO.Directory]::CreateTempSubdirectory('folders-baseline-trx-').FullName
    $trxPath = Join-Path $trxDirectory $trxName
    $exitCode = 1
    try {
        $arguments = @(
            'test',
            '--project',
            $ProjectPath,
            '--configuration',
            'Release',
            '--no-build',
            '--filter-class',
            $TestClass,
            '--results-directory',
            $trxDirectory,
            '--report-xunit-trx',
            '--report-xunit-trx-filename',
            $trxName
        )
        Write-Host "BASELINE-CI category=unit-tests project=$ProjectPath selector=$TestClass"
        $output = & dotnet @arguments 2>&1
        $exitCode = $LASTEXITCODE
        $output | ForEach-Object { Write-Host $_ }

        $verification = Test-BehavioralTrxGateResult `
            -TrxPath $trxPath `
            -ExpectedClasses @($TestClass) `
            -DiscoveredTests $discovery.DiscoveredTests `
            -DiscoveryMode 'test-case' `
            -RunnerExitCode $exitCode `
            -GatePrefix 'BASELINE-CI'
        if (-not $verification.Passed) {
            Write-Host "BASELINE-CI category=unit-tests project=$ProjectPath status=failed reason=$($verification.Reason) selector=$TestClass"
            if ($exitCode -eq 0) {
                $exitCode = 1
            }
        }
    }
    finally {
        if (Test-Path -LiteralPath $trxDirectory) {
            Remove-Item -LiteralPath $trxDirectory -Recurse -Force
        }
    }

    $status = if ($exitCode -eq 0) { 'passed' } else { 'failed' }
    $script:results += [ordered]@{
        category = 'unit-tests'
        project_path = $ProjectPath
        selector = $TestClass
        status = $status
        exit_code = $exitCode
    }
    Write-BaselineCiReport -Status $(if ($exitCode -eq 0) { 'in-progress' } else { 'failed' }) -Results $script:results
    if ($exitCode -ne 0) {
        exit $exitCode
    }
}

function Assert-DependencyMode {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [AllowEmptyCollection()][string[]]$AdditionalArguments = @(),
        [Parameter(Mandatory = $true)][hashtable]$ExpectedProperties
    )

    $projectPath = 'tests/Hexalith.Folders.UI.Tests/Hexalith.Folders.UI.Tests.csproj'
    $propertyNames = @(
        'Configuration',
        'UseHexalithProjectReferences',
        'UseNuGetDeps',
        'HexalithEventStoreFromSource',
        'HexalithTenantsFromSource',
        'HexalithMemoriesFromSource',
        'HexalithFrontComposerFromSource',
        'HexalithFrontComposerTestingFromSource'
    )
    $arguments = @('msbuild', $projectPath, "-getProperty:$($propertyNames -join ',')") + $AdditionalArguments

    Write-Host "BASELINE-CI category=dependency-mode project=$projectPath evaluation=$Label"
    $rawOutput = (& dotnet @arguments | Out-String)
    $exitCode = $LASTEXITCODE
    $status = 'failed'
    if ($exitCode -eq 0) {
        try {
            $evaluation = $rawOutput | ConvertFrom-Json
            foreach ($propertyName in $ExpectedProperties.Keys) {
                $actual = [string]$evaluation.Properties.$propertyName
                $expected = [string]$ExpectedProperties[$propertyName]
                if ($actual -cne $expected) {
                    throw "Dependency mode evaluation '$Label' expected $propertyName='$expected' but found '$actual'."
                }
            }

            $status = 'passed'
        }
        catch {
            Write-Host "BASELINE-CI dependency-mode failure: $($_.Exception.Message)" -ForegroundColor Red
            $exitCode = 1
        }
    }

    $script:results += [ordered]@{
        category = 'dependency-mode'
        project_path = "$projectPath [$Label]"
        status = $status
        exit_code = $exitCode
    }
    Write-BaselineCiReport -Status $(if ($exitCode -eq 0) { 'in-progress' } else { 'failed' }) -Results $script:results

    if ($exitCode -ne 0) {
        exit $exitCode
    }
}

try {
    Push-Location $repositoryRoot
    $pushed = $true

    if ($VerifyReportFreshness) {
        $currentSourceState = Get-BaselineCiSourceState -RootPath $repositoryRoot
        $evaluation = Test-BaselineCiReportFreshness -ReportFilePath $resolvedReportPath -CurrentSourceState $currentSourceState
        if ($InvalidateStaleReport -and ($evaluation['effective_status'] -ceq 'stale') -and ($evaluation['recorded_status'] -ceq 'passed') -and $evaluation['can_invalidate']) {
            Set-BaselineCiReportStale -ReportFilePath $resolvedReportPath -Evaluation $evaluation
        }

        $expectedInputsText = if ($null -eq $evaluation['expected_input_count']) { 'none' } else { [string]$evaluation['expected_input_count'] }
        Write-Host "BASELINE-CI freshness report_path=$reportPathMetadata recorded_status=$($evaluation['recorded_status']) effective_status=$($evaluation['effective_status']) reason=$($evaluation['reason']) expected_digest=$($evaluation['expected_digest_prefix']) actual_digest=$($evaluation['actual_digest_prefix']) expected_inputs=$expectedInputsText actual_inputs=$($evaluation['actual_input_count'])"
        if (-not $evaluation['is_fresh']) {
            exit 2
        }

        exit 0
    }

    $script:sourceState = Get-BaselineCiSourceState -RootPath $repositoryRoot
    if ([bool]$script:sourceState['symlink_detected']) {
        Write-Host 'BASELINE-CI error reason=symlink-in-source-state'
        exit 2
    }
    New-Item -ItemType Directory -Force -Path $reportDirectory | Out-Null
    Write-BaselineCiReport -Status 'discovered' -Results $results

    $sourceModeProperties = @{
        Configuration = 'Debug'
        UseHexalithProjectReferences = 'true'
        UseNuGetDeps = 'false'
        HexalithEventStoreFromSource = 'true'
        HexalithTenantsFromSource = 'true'
        HexalithMemoriesFromSource = 'true'
        HexalithFrontComposerFromSource = 'true'
        HexalithFrontComposerTestingFromSource = 'true'
    }
    Assert-DependencyMode -Label 'default' -AdditionalArguments @('-p:CI=false') -ExpectedProperties $sourceModeProperties
    Assert-DependencyMode -Label 'debug' -AdditionalArguments @('-p:CI=false', '-p:Configuration=Debug') -ExpectedProperties $sourceModeProperties
    $packageModeProperties = @{
        Configuration = 'Release'
        UseHexalithProjectReferences = 'false'
        UseNuGetDeps = 'true'
        HexalithEventStoreFromSource = ''
        HexalithTenantsFromSource = ''
        HexalithMemoriesFromSource = ''
        HexalithFrontComposerFromSource = ''
        HexalithFrontComposerTestingFromSource = ''
    }
    Assert-DependencyMode -Label 'release-package' -AdditionalArguments @('-p:Configuration=Release', '-p:UseNuGetDeps=true') -ExpectedProperties $packageModeProperties
    $ciPackageModeProperties = $packageModeProperties.Clone()
    $ciPackageModeProperties.Configuration = 'Debug'
    Assert-DependencyMode -Label 'ci-package' -AdditionalArguments @('-p:CI=true') -ExpectedProperties $ciPackageModeProperties

    if (-not $SkipRestoreBuild) {
        Invoke-BaselineCommand -Category 'restore' -Arguments @('restore', 'Hexalith.Folders.CI.slnx', '-p:Configuration=Release', '-p:UseNuGetDeps=true', '-m:1')
        Invoke-BaselineCommand -Category 'build' -Arguments @('build', 'Hexalith.Folders.CI.slnx', '--configuration', 'Release', '-p:UseNuGetDeps=true', '--no-restore', '-warnaserror', '-m:1')
    }

    # Scope format/lint to this repository's own source (src/tests/samples). The host
    # build requires sibling submodule working trees to be present, but those submodules
    # are independent repositories with their own formatting standards (e.g. CRLF
    # line-endings) and must not be evaluated by this repository's baseline gate.
    Invoke-BaselineCommand -Category 'format' -Arguments @('format', 'whitespace', 'Hexalith.Folders.CI.slnx', '--verify-no-changes', '--no-restore', '--include', './src/', './tests/', './samples/')
    # These two existing diagnostics span hundreds of files and cannot be auto-fixed
    # safely in test methods. Keep all other warning-level analyzer checks active.
    Invoke-BaselineCommand -Category 'lint' -Arguments @('format', 'analyzers', 'Hexalith.Folders.CI.slnx', '--verify-no-changes', '--no-restore', '--severity', 'warn', '--include', './src/', './tests/', './samples/', '--exclude-diagnostics', 'CA1822', 'CA2007')

    foreach ($testProject in $unitTestProjects) {
        $projectName = [System.IO.Path]::GetFileNameWithoutExtension($testProject.project_path)
        if ($testProject.Contains('runner_classes')) {
            foreach ($testClass in $testProject.runner_classes) {
                Invoke-BaselineSelectedClass -ProjectPath $testProject.project_path -TestClass $testClass
            }
            continue
        }

        if ($testProject.runner_arguments.Count -gt 0) {
            $projectDirectory = Split-Path -Parent $testProject.project_path
            $testAssembly = Join-Path $projectDirectory "bin/Release/net11.0/$projectName.dll"
            $testArguments = @($testAssembly, '-noLogo', '-noColor') + @($testProject.runner_arguments) + @('-result-trx', (Join-Path $reportDirectory "$projectName.trx"))
        }
        else {
            $testArguments = @('test', $testProject.project_path, '--configuration', 'Release', '--no-restore', '--no-build', '--report-xunit-trx', '--report-xunit-trx-filename', "$projectName.trx")
        }

        Invoke-BaselineCommand -Category 'unit-tests' -ProjectPath $testProject.project_path -Arguments $testArguments
    }

    $packageModeProject = 'tests/Hexalith.Folders.UI.Tests/Hexalith.Folders.UI.Tests.csproj'
    Invoke-BaselineCommand -Category 'package-mode-restore' -ProjectPath $packageModeProject -Arguments @('restore', $packageModeProject, '-p:Configuration=Release', '-p:UseNuGetDeps=true', '--force', '-m:1')
    Invoke-BaselineCommand -Category 'package-mode-build' -ProjectPath $packageModeProject -Arguments @('build', $packageModeProject, '-c', 'Release', '-p:UseNuGetDeps=true', '--no-restore', '-m:1')
    Invoke-BaselineCommand -Category 'package-mode-test' -ProjectPath $packageModeProject -Arguments @('test', $packageModeProject, '-c', 'Release', '-p:UseNuGetDeps=true', '--no-restore', '--no-build')

    $finalSourceState = Get-BaselineCiSourceState -RootPath $repositoryRoot
    if ([bool]$finalSourceState['symlink_detected']) {
        $invalidation = [ordered]@{
            reason = 'symlink-in-source-state'
            expected_digest_prefix = (Get-DigestPrefix -Digest ([string]$script:sourceState['digest']))
            actual_digest_prefix = (Get-DigestPrefix -Digest ([string]$finalSourceState['digest']))
            expected_input_count = [int]$script:sourceState['input_count']
            actual_input_count = [int]$finalSourceState['input_count']
        }
        Write-BaselineCiReport -Status 'stale' -Results $results -SourceState $script:sourceState -Invalidation $invalidation
        Write-Host "BASELINE-CI freshness report_path=$reportPathMetadata recorded_status=in-progress effective_status=stale reason=symlink-in-source-state expected_digest=$($invalidation['expected_digest_prefix']) actual_digest=$($invalidation['actual_digest_prefix']) expected_inputs=$($invalidation['expected_input_count']) actual_inputs=$($invalidation['actual_input_count'])"
        exit 2
    }
    if (($finalSourceState['digest'] -cne $script:sourceState['digest']) -or ($finalSourceState['input_count'] -ne $script:sourceState['input_count'])) {
        $invalidation = [ordered]@{
            reason = 'source-mutated-during-run'
            expected_digest_prefix = (Get-DigestPrefix -Digest ([string]$script:sourceState['digest']))
            actual_digest_prefix = (Get-DigestPrefix -Digest ([string]$finalSourceState['digest']))
            expected_input_count = [int]$script:sourceState['input_count']
            actual_input_count = [int]$finalSourceState['input_count']
        }
        Write-BaselineCiReport -Status 'stale' -Results $results -SourceState $script:sourceState -Invalidation $invalidation
        Write-Host "BASELINE-CI freshness report_path=$reportPathMetadata recorded_status=in-progress effective_status=stale reason=source-mutated-during-run expected_digest=$($invalidation['expected_digest_prefix']) actual_digest=$($invalidation['actual_digest_prefix']) expected_inputs=$($invalidation['expected_input_count']) actual_inputs=$($invalidation['actual_input_count'])"
        exit 2
    }

    $script:sourceState = $finalSourceState
    Write-BaselineCiReport -Status 'passed' -Results $results -SourceState $finalSourceState
}
finally {
    if ($pushed) {
        Pop-Location
    }
}
