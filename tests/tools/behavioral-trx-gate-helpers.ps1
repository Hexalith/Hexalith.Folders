#Requires -Version 7

Set-StrictMode -Version Latest

function Resolve-GateReportTarget {
    param(
        [Parameter(Mandatory = $true)][string]$RepositoryRoot,
        [Parameter(Mandatory = $true)][string]$DefaultRelativePath,
        [AllowEmptyString()][string]$OutputPath = ''
    )

    $normalizedDefault = $DefaultRelativePath.Replace('\', '/')
    if ([string]::IsNullOrWhiteSpace($OutputPath)) {
        $fullPath = [System.IO.Path]::GetFullPath((Join-Path $RepositoryRoot $normalizedDefault))
        return [ordered]@{
            FullPath = $fullPath
            Directory = Split-Path -Parent $fullPath
            ReportPathMetadata = $normalizedDefault
        }
    }

    $fullPath = if ([System.IO.Path]::IsPathRooted($OutputPath)) {
        [System.IO.Path]::GetFullPath($OutputPath)
    }
    else {
        [System.IO.Path]::GetFullPath((Join-Path $RepositoryRoot $OutputPath))
    }

    $relative = [System.IO.Path]::GetRelativePath($RepositoryRoot, $fullPath).Replace('\', '/')
    $isOutsideRepository = $relative.StartsWith('..', [System.StringComparison]::Ordinal) -or [System.IO.Path]::IsPathRooted($relative)
    $metadataPath = if ($isOutsideRepository) { $normalizedDefault } else { $relative }

    return [ordered]@{
        FullPath = $fullPath
        Directory = Split-Path -Parent $fullPath
        ReportPathMetadata = $metadataPath
    }
}

function Parse-MtpDiscoveredTests {
    param(
        [AllowEmptyCollection()][object[]]$CommandOutput = @(),
        [Parameter(Mandatory = $true)][int]$CommandExitCode,
        [Parameter(Mandatory = $true)][string[]]$ExpectedClasses,
        [string]$GatePrefix = 'CONFORMANCE'
    )

    if ($CommandExitCode -ne 0) {
        return [ordered]@{
            Passed = $false
            Reason = 'discovery-nonzero-exit'
            Message = "$GatePrefix-GATE-VACUOUS: test discovery exited with code $CommandExitCode."
            DiscoveredTests = @()
            Count = 0
        }
    }

    if ($ExpectedClasses.Count -eq 0) {
        return [ordered]@{
            Passed = $false
            Reason = 'no-expected-classes'
            Message = "$GatePrefix-GATE-VACUOUS: no target test classes were specified for discovery."
            DiscoveredTests = @()
            Count = 0
        }
    }

    $headerCount = $null
    $footerCount = $null
    $inTestList = $false
    $discovered = [System.Collections.Generic.List[string]]::new()

    foreach ($rawLine in $CommandOutput) {
        $line = if ($null -eq $rawLine) { '' } else { [string]$rawLine }

        if ($line -match '^Discovered\s+(\d+)\s+tests?\s+in\s+assembly\b') {
            $headerCount = [int]$Matches[1]
            $inTestList = $true
            continue
        }

        if ($line -match '^Discovered\s+(\d+)\s+tests?\.\s*$') {
            $footerCount = [int]$Matches[1]
            $inTestList = $false
            continue
        }

        if ($inTestList) {
            if ([string]::IsNullOrWhiteSpace($line)) {
                $inTestList = $false
                continue
            }

            if ($line -match '^\s{2,}(.+)$') {
                $testName = $Matches[1].Trim()
                if (-not [string]::IsNullOrWhiteSpace($testName)) {
                    $discovered.Add($testName)
                }
            }
        }
    }

    if ($null -eq $headerCount -or $null -eq $footerCount) {
        return [ordered]@{
            Passed = $false
            Reason = 'malformed-discovery-output'
            Message = "$GatePrefix-GATE-VACUOUS: test discovery output did not contain expected summary markers."
            DiscoveredTests = @()
            Count = 0
        }
    }

    if ($headerCount -ne $footerCount -or $discovered.Count -ne $headerCount) {
        return [ordered]@{
            Passed = $false
            Reason = 'discovery-count-mismatch'
            Message = "$GatePrefix-GATE-VACUOUS: test discovery count mismatch (header=$headerCount footer=$footerCount parsed=$($discovered.Count))."
            DiscoveredTests = @()
            Count = 0
        }
    }

    if ($discovered.Count -eq 0) {
        return [ordered]@{
            Passed = $false
            Reason = 'zero-discovered-tests'
            Message = "$GatePrefix-GATE-VACUOUS: test discovery returned 0 tests for the target class selector."
            DiscoveredTests = @()
            Count = 0
        }
    }

    return [ordered]@{
        Passed = $true
        Reason = 'discovered'
        Message = "Discovered $($discovered.Count) test case(s)."
        DiscoveredTests = $discovered.ToArray()
        Count = $discovered.Count
    }
}

function Get-MtpDiscoveredTests {
    param(
        [Parameter(Mandatory = $true)][string]$TestProject,
        [Parameter(Mandatory = $true)][string]$Configuration,
        [Parameter(Mandatory = $true)][string[]]$ExpectedClasses,
        [string]$GatePrefix = 'CONFORMANCE'
    )

    $PSNativeCommandUseErrorActionPreference = $false
    $arguments = @(
        'test',
        '--project', $TestProject,
        '--configuration', $Configuration,
        '--no-build'
    )
    foreach ($testClass in $ExpectedClasses) {
        $arguments += @('--filter-class', $testClass)
    }
    $arguments += '--list-tests'

    $output = & dotnet @arguments 2>&1
    $exitCode = $LASTEXITCODE
    return Parse-MtpDiscoveredTests -CommandOutput $output -CommandExitCode $exitCode -ExpectedClasses $ExpectedClasses -GatePrefix $GatePrefix
}

function Test-BehavioralTrxGateResult {
    param(
        [Parameter(Mandatory = $true)][string]$TrxPath,
        [Parameter(Mandatory = $true)][string[]]$ExpectedClasses,
        [AllowEmptyCollection()][string[]]$DiscoveredTests = @(),
        [ValidateSet('test-case')][string]$DiscoveryMode = 'test-case',
        [int]$RunnerExitCode = 0,
        [string]$GatePrefix = 'CONFORMANCE'
    )

    function New-VerificationOutcome {
        param(
            [bool]$Passed,
            [string]$Reason,
            [string]$Message,
            [int]$DiscoveredCount = 0,
            [int]$ExecutedCount = 0,
            [int]$PassedCount = 0,
            [int]$NonPassingCount = 0,
            [int]$UnexpectedClassCount = 0,
            [int]$MissingCount = 0,
            [int]$ExtraCount = 0
        )

        return [ordered]@{
            Passed = $Passed
            Reason = $Reason
            Message = $Message
            DiscoveredCount = $DiscoveredCount
            ExecutedCount = $ExecutedCount
            PassedCount = $PassedCount
            NonPassingCount = $NonPassingCount
            UnexpectedClassCount = $UnexpectedClassCount
            MissingCount = $MissingCount
            ExtraCount = $ExtraCount
        }
    }

    if ($RunnerExitCode -ne 0) {
        return New-VerificationOutcome -Passed $false -Reason 'runner-nonzero-exit' `
            -Message "$GatePrefix-GATE-FAILED: test runner exited with code $RunnerExitCode." `
            -DiscoveredCount $DiscoveredTests.Count
    }

    if ($ExpectedClasses.Count -eq 0) {
        return New-VerificationOutcome -Passed $false -Reason 'no-expected-classes' `
            -Message "$GatePrefix-GATE-VACUOUS: no target test classes were provided for TRX verification."
    }

    if ($DiscoveredTests.Count -eq 0) {
        return New-VerificationOutcome -Passed $false -Reason 'zero-discovered-tests' `
            -Message "$GatePrefix-GATE-VACUOUS: dynamic discovery returned 0 expected tests."
    }

    if ([string]::IsNullOrWhiteSpace($TrxPath) -or -not (Test-Path -LiteralPath $TrxPath -PathType Leaf)) {
        return New-VerificationOutcome -Passed $false -Reason 'missing-trx-report' `
            -Message "$GatePrefix-GATE-VACUOUS: TRX report was not generated." `
            -DiscoveredCount $DiscoveredTests.Count
    }

    $trx = $null
    try {
        [xml]$trx = Get-Content -Raw -LiteralPath $TrxPath
    }
    catch {
        return New-VerificationOutcome -Passed $false -Reason 'malformed-trx-report' `
            -Message "$GatePrefix-GATE-VACUOUS: TRX report could not be parsed as valid XML." `
            -DiscoveredCount $DiscoveredTests.Count
    }

    if ($null -eq $trx -or $null -eq $trx.DocumentElement -or $trx.DocumentElement.LocalName -cne 'TestRun') {
        return New-VerificationOutcome -Passed $false -Reason 'malformed-trx-report' `
            -Message "$GatePrefix-GATE-VACUOUS: TRX XML is missing the TestRun root element." `
            -DiscoveredCount $DiscoveredTests.Count
    }

    $expectedClassSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($expectedClass in $ExpectedClasses) {
        if (-not [string]::IsNullOrWhiteSpace($expectedClass)) {
            [void]$expectedClassSet.Add($expectedClass.Trim())
        }
    }

    $definitionsById = [System.Collections.Generic.Dictionary[string, hashtable]]::new([System.StringComparer]::Ordinal)
    $unitTestNodes = $trx.SelectNodes('//*[local-name()="TestDefinitions"]/*[local-name()="UnitTest"]')
    if ($null -ne $unitTestNodes) {
        foreach ($unitTest in $unitTestNodes) {
            $id = $unitTest.GetAttribute('id')
            $name = $unitTest.GetAttribute('name')
            $testMethod = $unitTest.SelectSingleNode('./*[local-name()="TestMethod"]')
            $rawClassName = if ($null -ne $testMethod) { $testMethod.GetAttribute('className') } else { '' }
            $methodName = if ($null -ne $testMethod) { $testMethod.GetAttribute('name') } else { '' }

            if ([string]::IsNullOrWhiteSpace($id) -or [string]::IsNullOrWhiteSpace($name) -or [string]::IsNullOrWhiteSpace($rawClassName) -or [string]::IsNullOrWhiteSpace($methodName)) {
                return New-VerificationOutcome -Passed $false -Reason 'malformed-trx-definition' `
                    -Message "$GatePrefix-GATE-VACUOUS: TRX UnitTest definition is missing required metadata." `
                    -DiscoveredCount $DiscoveredTests.Count
            }

            if ($definitionsById.ContainsKey($id)) {
                return New-VerificationOutcome -Passed $false -Reason 'duplicate-trx-definition' `
                    -Message "$GatePrefix-GATE-VACUOUS: TRX report contains duplicate UnitTest definitions." `
                    -DiscoveredCount $DiscoveredTests.Count
            }

            $normalizedClassName = ($rawClassName -split ',')[0].Trim()
            $definitionsById[$id] = @{
                Id = $id
                Name = $name
                ClassName = $normalizedClassName
                MethodName = $methodName
            }
        }
    }

    $resultNodes = $trx.SelectNodes('//*[local-name()="Results"]/*[local-name()="UnitTestResult"]')
    $executedCount = if ($null -eq $resultNodes) { 0 } else { $resultNodes.Count }
    if ($executedCount -eq 0) {
        return New-VerificationOutcome -Passed $false -Reason 'zero-executed-tests' `
            -Message "$GatePrefix-GATE-VACUOUS: zero test results were recorded in the TRX report." `
            -DiscoveredCount $DiscoveredTests.Count
    }

    $passedCount = 0
    $nonPassingCount = 0
    $unexpectedClassCount = 0
    $orphanCount = 0
    $nonPassingOutcomes = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $seenResultTestIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $passedCaseCounts = [System.Collections.Generic.Dictionary[string, int]]::new([System.StringComparer]::Ordinal)
    $observedClasses = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)

    foreach ($resultNode in $resultNodes) {
        $testId = $resultNode.GetAttribute('testId')
        $outcome = $resultNode.GetAttribute('outcome')

        if ([string]::IsNullOrWhiteSpace($testId) -or -not $definitionsById.ContainsKey($testId)) {
            $orphanCount++
            continue
        }

        if (-not $seenResultTestIds.Add($testId)) {
            return New-VerificationOutcome -Passed $false -Reason 'duplicate-test-result' `
                -Message "$GatePrefix-GATE-VACUOUS: TRX report recorded duplicate results for a testId." `
                -DiscoveredCount $DiscoveredTests.Count -ExecutedCount $executedCount
        }

        $definition = $definitionsById[$testId]
        if (-not $expectedClassSet.Contains($definition.ClassName)) {
            $unexpectedClassCount++
            continue
        }

        if ($outcome -cne 'Passed') {
            $nonPassingCount++
            $label = if ([string]::IsNullOrWhiteSpace($outcome)) { 'Empty' } else { $outcome }
            [void]$nonPassingOutcomes.Add($label)
            continue
        }

        $passedCount++
        [void]$observedClasses.Add($definition.ClassName)
        $currentCount = 0
        if ($passedCaseCounts.TryGetValue($definition.Name, [ref]$currentCount)) {
            $passedCaseCounts[$definition.Name] = $currentCount + 1
        }
        else {
            $passedCaseCounts[$definition.Name] = 1
        }
    }

    if ($orphanCount -gt 0) {
        return New-VerificationOutcome -Passed $false -Reason 'orphan-test-result' `
            -Message "$GatePrefix-GATE-VACUOUS: $orphanCount TRX result(s) did not resolve to a UnitTest definition." `
            -DiscoveredCount $DiscoveredTests.Count -ExecutedCount $executedCount -PassedCount $passedCount
    }

    if ($unexpectedClassCount -gt 0) {
        return New-VerificationOutcome -Passed $false -Reason 'unexpected-test-class' `
            -Message "$GatePrefix-GATE-VACUOUS: $unexpectedClassCount executed test(s) belonged to an unexpected class." `
            -DiscoveredCount $DiscoveredTests.Count -ExecutedCount $executedCount -PassedCount $passedCount `
            -UnexpectedClassCount $unexpectedClassCount
    }

    if ($nonPassingCount -gt 0) {
        $outcomeSummary = ($nonPassingOutcomes | Sort-Object) -join ','
        return New-VerificationOutcome -Passed $false -Reason 'non-passing-outcomes' `
            -Message "$GatePrefix-GATE-FAILED: $nonPassingCount test result(s) did not pass (outcomes=$outcomeSummary)." `
            -DiscoveredCount $DiscoveredTests.Count -ExecutedCount $executedCount -PassedCount $passedCount `
            -NonPassingCount $nonPassingCount
    }

    $countersNode = $trx.SelectSingleNode('//*[local-name()="ResultSummary"]/*[local-name()="Counters"]')
    if ($null -ne $countersNode) {
        foreach ($forbiddenCounter in @('failed', 'error', 'timeout', 'aborted', 'inconclusive', 'passedButRunAborted', 'notRunnable', 'notExecuted', 'disconnected', 'warning', 'pending')) {
            $rawCounter = $countersNode.GetAttribute($forbiddenCounter)
            if (-not [string]::IsNullOrWhiteSpace($rawCounter)) {
                $parsedCounter = 0
                if (-not [int]::TryParse($rawCounter, [ref]$parsedCounter) -or $parsedCounter -gt 0) {
                    return New-VerificationOutcome -Passed $false -Reason 'non-passing-outcomes' `
                        -Message "$GatePrefix-GATE-FAILED: TRX summary counter '$forbiddenCounter' was non-zero ($rawCounter)." `
                        -DiscoveredCount $DiscoveredTests.Count -ExecutedCount $executedCount -PassedCount $passedCount `
                        -NonPassingCount ([Math]::Max(1, $parsedCounter))
                }
            }
        }

        $summaryPassedRaw = $countersNode.GetAttribute('passed')
        $summaryExecutedRaw = $countersNode.GetAttribute('executed')
        $summaryPassed = 0
        $summaryExecuted = 0
        if (-not [string]::IsNullOrWhiteSpace($summaryPassedRaw) -and -not [string]::IsNullOrWhiteSpace($summaryExecutedRaw)) {
            if (-not [int]::TryParse($summaryPassedRaw, [ref]$summaryPassed) `
                    -or -not [int]::TryParse($summaryExecutedRaw, [ref]$summaryExecuted) `
                    -or $summaryPassed -ne $passedCount `
                    -or $summaryExecuted -ne $executedCount) {
                return New-VerificationOutcome -Passed $false -Reason 'trx-counter-mismatch' `
                    -Message "$GatePrefix-GATE-VACUOUS: TRX summary counters (executed=$summaryExecutedRaw passed=$summaryPassedRaw) did not match recorded results (executed=$executedCount passed=$passedCount)." `
                    -DiscoveredCount $DiscoveredTests.Count -ExecutedCount $executedCount -PassedCount $passedCount
            }
        }
    }

    foreach ($expectedClass in $expectedClassSet) {
        if (-not $observedClasses.Contains($expectedClass)) {
            return New-VerificationOutcome -Passed $false -Reason 'empty-expected-class' `
                -Message "$GatePrefix-GATE-VACUOUS: target class '$expectedClass' had 0 passing test results." `
                -DiscoveredCount $DiscoveredTests.Count -ExecutedCount $executedCount -PassedCount $passedCount `
                -MissingCount 1
        }
    }

    $missingCount = 0
    $extraCount = 0

    $discoveredCounts = [System.Collections.Generic.Dictionary[string, int]]::new([System.StringComparer]::Ordinal)
    foreach ($testCase in $DiscoveredTests) {
        $count = 0
        if ($discoveredCounts.TryGetValue($testCase, [ref]$count)) {
            $discoveredCounts[$testCase] = $count + 1
        }
        else {
            $discoveredCounts[$testCase] = 1
        }
    }

    foreach ($entry in $discoveredCounts.GetEnumerator()) {
        $observed = 0
        [void]$passedCaseCounts.TryGetValue($entry.Key, [ref]$observed)
        if ($observed -lt $entry.Value) {
            $missingCount += ($entry.Value - $observed)
        }
    }

    foreach ($entry in $passedCaseCounts.GetEnumerator()) {
        $expected = 0
        [void]$discoveredCounts.TryGetValue($entry.Key, [ref]$expected)
        if ($entry.Value -gt $expected) {
            $extraCount += ($entry.Value - $expected)
        }
    }

    if ($missingCount -gt 0) {
        return New-VerificationOutcome -Passed $false -Reason 'missing-discovered-tests' `
            -Message "$GatePrefix-GATE-VACUOUS: $missingCount discovered test(s) had no passing result in the TRX report." `
            -DiscoveredCount $DiscoveredTests.Count -ExecutedCount $executedCount -PassedCount $passedCount `
            -MissingCount $missingCount -ExtraCount $extraCount
    }

    if ($extraCount -gt 0) {
        return New-VerificationOutcome -Passed $false -Reason 'unexpected-executed-tests' `
            -Message "$GatePrefix-GATE-VACUOUS: $extraCount executed test(s) were outside the dynamic discovery denominator." `
            -DiscoveredCount $DiscoveredTests.Count -ExecutedCount $executedCount -PassedCount $passedCount `
            -MissingCount $missingCount -ExtraCount $extraCount
    }

    return New-VerificationOutcome -Passed $true -Reason 'passed' `
        -Message "Verified $passedCount passing test case(s) matching $($DiscoveredTests.Count) discovered test(s) across $($expectedClassSet.Count) class(es)." `
        -DiscoveredCount $DiscoveredTests.Count -ExecutedCount $executedCount -PassedCount $passedCount
}

function Get-RootSubmodulePaths {
    param(
        [Parameter(Mandatory = $true)][string]$RepositoryRoot
    )

    $gitmodulesPath = Join-Path $RepositoryRoot '.gitmodules'
    if (-not (Test-Path -LiteralPath $gitmodulesPath -PathType Leaf)) {
        throw 'Missing root .gitmodules file.'
    }

    $paths = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($line in (Get-Content -LiteralPath $gitmodulesPath)) {
        if ($line -match '^\s*path\s*=\s*(.+?)\s*$') {
            $normalized = $Matches[1].Trim().Replace('\', '/')
            if (-not [string]::IsNullOrWhiteSpace($normalized)) {
                [void]$paths.Add($normalized)
            }
        }
    }

    if ($paths.Count -eq 0) {
        throw 'Root .gitmodules declared zero submodule paths.'
    }

    return $paths
}

function Test-RootSubmoduleCommandsInText {
    param(
        [Parameter(Mandatory = $true)][string]$Text,
        [Parameter(Mandatory = $true)][System.Collections.Generic.HashSet[string]]$DeclaredSubmodulePaths,
        [switch]$RequireCommand
    )

    $recursiveFlag = '--' + 'recursive'
    $recurseSubmodulesFlag = '--' + 'recurse-submodules'

    if ($Text.Contains($recursiveFlag, [System.StringComparison]::OrdinalIgnoreCase) `
            -or $Text.Contains($recurseSubmodulesFlag, [System.StringComparison]::OrdinalIgnoreCase)) {
        return [ordered]@{ Passed = $false; Reason = 'recursive-submodule-setup' }
    }

    if ($Text -match '(?i)git\s+submodule\s+update\b[^\r\n]*--remote\b') {
        return [ordered]@{ Passed = $false; Reason = 'remote-submodule-update' }
    }

    $matches = [regex]::Matches($Text, 'git\s+submodule\s+update\b([^\r\n`]*)', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if ($RequireCommand -and $matches.Count -eq 0) {
        return [ordered]@{ Passed = $false; Reason = 'missing-root-submodule-command' }
    }

    foreach ($match in $matches) {
        $tail = $match.Groups[1].Value.Trim().TrimEnd('.', ',', ';', ')')
        $tokens = @($tail -split '\s+' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        if ($tokens.Count -eq 0) {
            return [ordered]@{ Passed = $false; Reason = 'empty-root-submodule-command' }
        }

        $hasInit = $false
        $hasCheckout = $false
        $seenPath = $false
        $seenInCommand = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        foreach ($token in $tokens) {
            if ($token.StartsWith('-', [System.StringComparison]::Ordinal)) {
                if ($seenPath) {
                    return [ordered]@{ Passed = $false; Reason = "unexpected-submodule-flag:$token" }
                }

                if ($token -ceq '--init') {
                    if ($hasInit) {
                        return [ordered]@{ Passed = $false; Reason = 'duplicate-submodule-flag:--init' }
                    }

                    $hasInit = $true
                    continue
                }

                if ($token -ceq '--checkout') {
                    if ($hasCheckout) {
                        return [ordered]@{ Passed = $false; Reason = 'duplicate-submodule-flag:--checkout' }
                    }

                    $hasCheckout = $true
                    continue
                }

                return [ordered]@{ Passed = $false; Reason = "unexpected-submodule-flag:$token" }
            }

            $seenPath = $true
            if (-not $DeclaredSubmodulePaths.Contains($token)) {
                return [ordered]@{ Passed = $false; Reason = "undeclared-submodule-path:$token" }
            }

            if (-not $seenInCommand.Add($token)) {
                return [ordered]@{ Passed = $false; Reason = "duplicate-submodule-path:$token" }
            }
        }

        if (-not $hasInit) {
            return [ordered]@{ Passed = $false; Reason = 'missing-init-flag' }
        }

        if (-not $hasCheckout) {
            return [ordered]@{ Passed = $false; Reason = 'missing-checkout-flag' }
        }

        if ($seenInCommand.Count -eq 0) {
            return [ordered]@{ Passed = $false; Reason = 'missing-submodule-paths' }
        }
    }

    return [ordered]@{ Passed = $true; Reason = 'passed' }
}
