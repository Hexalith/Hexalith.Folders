#!/usr/bin/env python3
"""Run the Folders nightly provider classification, pinned profile, and redaction gates."""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import time
from typing import Any

CATEGORIES = [
    "forgejo-manifest-integrity",
    "forgejo-snapshot-coverage",
    "forgejo-drift-classification",
    "forgejo-sanitized-report",
    "github-pinned-profile-integrity",
    "credentialed-live-provider-evidence",
]

REQUIRED_SNAPSHOT_PATHS = (
    "/version",
    "/orgs/{org}/repos",
    "/repos/{owner}/{repo}",
    "/repos/{owner}/{repo}/branches/{branch}",
    "/repos/{owner}/{repo}/branch_protections/{name}",
    "/repos/{owner}/{repo}/contents",
    "/repos/{owner}/{repo}/contents/{filepath}",
    "/repos/{owner}/{repo}/git/refs/{ref}",
    "/repos/{owner}/{repo}/commits",
)

MANIFEST_PATH = "tests/contracts/forgejo/supported-versions.json"
GITHUB_PROFILE_PATH = "tests/contracts/github/pinned-profile.json"
GITHUB_PACKAGE_PIN_PATH = "references/Hexalith.Builds/Props/Directory.Packages.props"
CLASSIFICATION_FIXTURE_PATH = "tests/tools/forgejo-drift/classification-fixtures.json"
SANITIZED_REPORT_SCRIPT_PATH = "tests/tools/forgejo-drift/write_sanitized_forgejo_drift_report.py"
REQUIRED_INPUTS = (
    MANIFEST_PATH,
    CLASSIFICATION_FIXTURE_PATH,
    SANITIZED_REPORT_SCRIPT_PATH,
    GITHUB_PROFILE_PATH,
)

GATE_REL_PATH = "_bmad-output/gates/nightly-drift"
LATEST_REPORT_REL = f"{GATE_REL_PATH}/latest.json"
SANITIZED_REPORT_REL = f"{GATE_REL_PATH}/sanitized-forgejo-drift.json"

FORBIDDEN_DIAGNOSTICS = (
    "access_token=",
    "token=",
    "ghp_",
    "-----BEGIN",
    "user:",
    "@forgejo",
    "customer",
    "private-instance",
    "owner-secret",
    "repo-secret",
    "diff --git",
    "provider payload",
    "raw schema diff",
)


def provider_categories(provider: str) -> list[str]:
    prefix = f"{provider}-"
    return [category for category in CATEGORIES if category.startswith(prefix)]


def provider_hermetic_status(results: list[dict[str, Any]], categories: list[str]) -> str:
    if not categories:
        return "not_started"
    category_set = set(categories)
    observed = [row for row in results if row.get("category") in category_set]
    if not observed:
        return "not_started"
    if any(row.get("status") != "passed" for row in observed):
        return "failed"
    if len(observed) < len(categories):
        return "in_progress"
    return "passed"


class NightlyDriftGate:
    def __init__(self, repository_root: Path, provider_profile: str) -> None:
        self.repository_root = repository_root
        self.provider_profile = provider_profile
        self.report_dir = repository_root / GATE_REL_PATH
        self.latest_report_path = repository_root / LATEST_REPORT_REL
        self.sanitized_report_path = repository_root / SANITIZED_REPORT_REL
        self.results: list[dict[str, Any]] = []
        self.started = time.monotonic()

    def elapsed_ms(self) -> int:
        return int((time.monotonic() - self.started) * 1000)

    def add_result(self, category: str, status: str, severity: str, exit_code: int) -> None:
        self.results.append(
            {
                "category": category,
                "status": status,
                "severity": severity,
                "exit_code": exit_code,
            }
        )

    def write_report(
        self,
        status: str,
        manifest: dict[str, Any] | None,
        sanitized_report: dict[str, Any] | None,
    ) -> None:
        forgejo_status = provider_hermetic_status(self.results, provider_categories("forgejo"))
        github_status = provider_hermetic_status(self.results, provider_categories("github"))

        versions: list[dict[str, Any]] = []
        if manifest is not None:
            for entry in manifest.get("entries") or []:
                versions.append(
                    {
                        "provider_version": entry["version"],
                        "version_family": entry["versionFamily"],
                        "support_class": entry["supportClass"],
                        "snapshot_path": entry["snapshotPath"],
                        "compatibility_posture": entry["expectedApiCompatibilityPosture"],
                    }
                )

        payload = {
            "gate": "nightly-drift",
            "status": status,
            "report_path": LATEST_REPORT_REL,
            "diagnostic_policy": "metadata-only",
            "trigger_policy": "schedule_utc_or_manual_dispatch_default_branch",
            "providers": ["forgejo", "github"],
            "provider_profile": self.provider_profile,
            "categories": CATEGORIES,
            "manifest_path": MANIFEST_PATH,
            "github_profile_path": GITHUB_PROFILE_PATH,
            "classification_fixture_path": CLASSIFICATION_FIXTURE_PATH,
            "sanitized_report_path": SANITIZED_REPORT_REL,
            "provider_status": [
                {
                    "provider": "forgejo",
                    "hermetic_status": forgejo_status,
                    "evidence_kind": "pinned-swagger-snapshot-manifest-and-classification-fixtures",
                    "credentialed_live_evidence": "not_run",
                },
                {
                    "provider": "github",
                    "hermetic_status": github_status,
                    "evidence_kind": "pinned-profile-manifest-and-failure-mode-coverage-matrix",
                    "credentialed_live_evidence": "not_run",
                },
            ],
            "credentialed_live_provider_evidence": {
                "status": "not_run",
                "reason": (
                    "no credentialed provider lane runs in scheduled CI; C12 is closed on "
                    "hermetic plus scheduled containerized and fixture evidence only"
                ),
                "owner": "folders-provider-maintainers",
                "forgejo_command_shape": (
                    "operator-lane: dotnet Hexalith.Folders.Tests.dll -explicit on "
                    "-method Hexalith.Folders.Tests.Providers.Forgejo.ForgejoLiveEvidenceTests."
                    "ProductionProviderEmitsMetadataOnlyEvidence"
                ),
                "github_command_shape": "none; the live GitHub mutation archive is waived, not executed",
                "evidence_path": LATEST_REPORT_REL,
                "residual_debt": (
                    "credentialed live provider runs against both providers remain residual "
                    "provider-ready debt recorded in the OQ4 catalog"
                ),
                "closing_condition": (
                    "retire not_run only when an operator-run credentialed lane for both providers "
                    "archives metadata-only positive, denial and tenant-isolation evidence against "
                    "approved isolated installations, and the OQ4 catalog is re-cut with a new "
                    "version, digest and three fresh authority approvals"
                ),
            },
            "provider_versions": versions,
            "sanitized_report_schema": sanitized_report.get("schemaVersion") if sanitized_report else None,
            "elapsed_ms": self.elapsed_ms(),
            "results": self.results,
        }
        self.latest_report_path.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")

    def fail(self, category: str, reason: str) -> None:
        self.add_result(category, "failed", "failure", 1)
        self.write_report("failed", None, None)
        print(f"NIGHTLY-DRIFT-FAILED: category={category} reason={reason}", file=sys.stderr, flush=True)
        raise SystemExit(1)

    def assert_provider_hermetic_status_derivation(self) -> None:
        synthetic = ["synthetic-a", "synthetic-b"]
        cases = (
            ("passed", [{"category": "synthetic-a", "status": "passed"}, {"category": "synthetic-b", "status": "passed"}], synthetic),
            ("failed", [{"category": "synthetic-a", "status": "passed"}, {"category": "synthetic-b", "status": "failed"}], synthetic),
            ("in_progress", [{"category": "synthetic-a", "status": "passed"}], synthetic),
            ("not_started", [{"category": "unrelated-category", "status": "passed"}], synthetic),
            ("not_started", [], synthetic),
            ("not_started", [{"category": "synthetic-a", "status": "passed"}, {"category": "synthetic-b", "status": "passed"}], []),
        )
        for expected, sample_results, sample_categories in cases:
            actual = provider_hermetic_status(sample_results, sample_categories)
            if actual != expected:
                self.fail(
                    "github-pinned-profile-integrity",
                    f"hermetic-status-derivation-drift expected={expected} actual={actual}",
                )
        for provider in ("forgejo", "github"):
            if not provider_categories(provider):
                self.fail("github-pinned-profile-integrity", f"provider-category-inventory-empty provider={provider}")

    def assert_required_input(self, relative_path: str) -> None:
        if not (self.repository_root / relative_path).is_file():
            self.fail("forgejo-manifest-integrity", f"missing-input path={relative_path}")

    @staticmethod
    def manifest_integrity_hash(entry: dict[str, Any]) -> str:
        payload = "|".join(
            str(entry[field])
            for field in (
                "version",
                "versionFamily",
                "supportClass",
                "sourceUrl",
                "snapshotPath",
                "expectedApiCompatibilityPosture",
                "owner",
                "reviewer",
                "datedSource",
                "sourceArtifactSha256",
                "snapshotSha256",
                "expectedOperationCount",
            )
        )
        return "sha256:" + hashlib.sha256(payload.encode("utf-8")).hexdigest()

    def assert_manifest_integrity(self, manifest: dict[str, Any]) -> None:
        if manifest.get("schemaVersion") != "forgejo-supported-versions-v2":
            self.fail("forgejo-manifest-integrity", "manifest-schema-version-drift")
        entries = manifest.get("entries") or []
        versions = [entry.get("version") for entry in entries]
        if len(set(versions)) != len(versions):
            self.fail("forgejo-manifest-integrity", "duplicate-version")
        required_fields = (
            "version",
            "versionFamily",
            "supportClass",
            "sourceUrl",
            "snapshotPath",
            "expectedApiCompatibilityPosture",
            "owner",
            "reviewer",
            "datedSource",
            "sourceArtifactSha256",
            "snapshotSha256",
            "expectedOperationCount",
            "integrityHash",
        )
        for entry in entries:
            for field in required_fields:
                value = entry.get(field)
                if value is None or not str(value).strip():
                    self.fail("forgejo-manifest-integrity", f"missing-manifest-field field={field}")
            if entry["integrityHash"] != self.manifest_integrity_hash(entry):
                self.fail("forgejo-manifest-integrity", f"stale-integrity-hash version={entry['version']}")
            posture = entry["expectedApiCompatibilityPosture"]
            if posture not in {"supported", "additive-compatible"}:
                self.fail(
                    "forgejo-drift-classification",
                    f"blocking-drift-classification version={entry['version']} classification={posture}",
                )

    def assert_snapshot_coverage(self, manifest: dict[str, Any]) -> None:
        for entry in manifest.get("entries") or []:
            version = entry["version"]
            snapshot_path = self.repository_root / entry["snapshotPath"]
            if not snapshot_path.is_file():
                self.fail("forgejo-snapshot-coverage", f"missing-snapshot version={version}")
            digest = "sha256:" + hashlib.sha256(snapshot_path.read_bytes()).hexdigest()
            if entry["snapshotSha256"] != digest:
                self.fail("forgejo-snapshot-coverage", f"snapshot-hash-drift version={version}")
            snapshot = json.loads(snapshot_path.read_text(encoding="utf-8"))
            if snapshot.get("swagger") != "2.0":
                self.fail("forgejo-snapshot-coverage", f"snapshot-schema-drift version={version}")
            review = snapshot.get("x-hexalith-review") or {}
            if review.get("source") != entry["sourceUrl"] or (
                "sha256:" + str(review.get("sourceArtifactSha256") or "")
            ) != entry["sourceArtifactSha256"]:
                self.fail("forgejo-snapshot-coverage", f"snapshot-source-evidence-drift version={version}")
            paths = snapshot.get("paths") or {}
            for req_path in REQUIRED_SNAPSHOT_PATHS:
                if req_path not in paths:
                    self.fail(
                        "forgejo-snapshot-coverage",
                        f"missing-provider-operation-path version={version} path={req_path}",
                    )
            op_count = sum(len(ops) for ops in paths.values() if isinstance(ops, dict))
            if op_count != int(entry["expectedOperationCount"]):
                self.fail("forgejo-snapshot-coverage", f"used-operation-count-drift version={version}")

    def assert_drift_classification_fixtures(self, fixtures: dict[str, Any]) -> None:
        if fixtures.get("schemaVersion") != "forgejo-drift-classification-fixtures-v1":
            self.fail("forgejo-drift-classification", "classification-fixture-schema-drift")
        if fixtures.get("redactionPolicy") != "metadata-only":
            self.fail("forgejo-drift-classification", "classification-fixture-redaction-policy-drift")
        fixture_list = fixtures.get("fixtures") or []
        fixture_names = {item.get("changeKind") for item in fixture_list}
        for change_kind in ("additive-field", "removed-field", "type-change", "enum-new-string-value", "unknown-operation"):
            if change_kind not in fixture_names:
                self.fail("forgejo-drift-classification", f"missing-change-kind-fixture kind={change_kind}")
        for fixture in fixture_list:
            expected = fixture.get("expectedClassification")
            if expected == "unknown-unclassified" and fixture.get("severity") != "failure":
                self.fail("forgejo-drift-classification", "unknown-unclassified-not-failure")
            if expected == "breaking-incompatible" and fixture.get("severity") != "failure":
                self.fail("forgejo-drift-classification", "breaking-incompatible-not-failure")

    def assert_no_forbidden_diagnostics(self, text: str, category: str) -> None:
        text_lower = text.lower()
        for forbidden in FORBIDDEN_DIAGNOSTICS:
            if forbidden.lower() in text_lower:
                self.fail(category, "unsafe-diagnostic-material")

    def assert_sanitized_report(self, report: dict[str, Any]) -> None:
        if report.get("schemaVersion") != "forgejo-drift-report-v1":
            self.fail("forgejo-sanitized-report", "sanitized-report-schema-drift")
        retention = report.get("artifactRetention") or {}
        if retention.get("status") != "sanitized-metadata-only":
            self.fail("forgejo-sanitized-report", "sanitized-report-retention-policy-drift")
        if retention.get("rawSchemaDiffsRetained") is not False:
            self.fail("forgejo-sanitized-report", "raw-schema-diff-retention")
        redaction = report.get("redactionScan") or {}
        if redaction.get("status") != "passed":
            self.fail("forgejo-sanitized-report", "redaction-scan-failed")
        self.assert_no_forbidden_diagnostics(json.dumps(report), "forgejo-sanitized-report")

    def assert_github_pinned_profile(self, pinned_profile: dict[str, Any]) -> None:
        if pinned_profile.get("schemaVersion") != "github-pinned-profile-v1":
            self.fail("github-pinned-profile-integrity", "github-profile-schema-drift")
        for field in (
            "provider",
            "catalogPath",
            "catalogVersion",
            "packagePinPath",
            "octokitPackageVersion",
            "libGit2SharpPackageVersion",
            "libGit2SharpPinPath",
            "restApiVersion",
            "productHeader",
            "driftLane",
            "provingAssembly",
        ):
            value = pinned_profile.get(field)
            if value is None or not str(value).strip():
                self.fail("github-pinned-profile-integrity", f"missing-github-profile-field field={field}")
        if pinned_profile.get("networkCallsPermitted") is not False:
            self.fail("github-pinned-profile-integrity", "github-lane-network-call-permitted")

        profile_text = (self.repository_root / GITHUB_PROFILE_PATH).read_text(encoding="utf-8")
        self.assert_no_forbidden_diagnostics(profile_text, "github-pinned-profile-integrity")

        catalog_path = self.repository_root / pinned_profile["catalogPath"]
        if not catalog_path.is_file():
            self.fail("github-pinned-profile-integrity", "missing-catalog")
        catalog = catalog_path.read_text(encoding="utf-8")

        if f"- Catalog version: `{pinned_profile['catalogVersion']}`" not in catalog:
            self.fail("github-pinned-profile-integrity", "catalog-version-drift")
        if f"Octokit `{pinned_profile['octokitPackageVersion']}`" not in catalog:
            self.fail("github-pinned-profile-integrity", "catalog-package-version-drift")
        if f"X-GitHub-Api-Version: {pinned_profile['restApiVersion']}" not in catalog:
            self.fail("github-pinned-profile-integrity", "catalog-api-version-drift")
        if f"`{pinned_profile['productHeader']}`" not in catalog:
            self.fail("github-pinned-profile-integrity", "catalog-product-header-drift")

        package_pin = (self.repository_root / GITHUB_PACKAGE_PIN_PATH).read_text(encoding="utf-8")
        expected_pin = f'PackageVersion Include="Octokit" Version="{pinned_profile["octokitPackageVersion"]}"'
        if expected_pin not in package_pin:
            self.fail("github-pinned-profile-integrity", "package-pin-drift")

        if f"LibGit2Sharp `{pinned_profile['libGit2SharpPackageVersion']}`" not in catalog:
            self.fail("github-pinned-profile-integrity", "catalog-native-package-version-drift")

        native_pin = (self.repository_root / pinned_profile["libGit2SharpPinPath"]).read_text(encoding="utf-8")
        expected_native_pin = (
            f'PackageVersion Include="LibGit2Sharp" Version="{pinned_profile["libGit2SharpPackageVersion"]}"'
        )
        if expected_native_pin not in native_pin:
            self.fail("github-pinned-profile-integrity", "native-package-pin-drift")

        coverage = pinned_profile.get("failureModeCoverage") or []
        categories = [row.get("providerNeutralCategory") for row in coverage]
        if not categories:
            self.fail("github-pinned-profile-integrity", "empty-failure-mode-coverage")
        if len(set(categories)) != len(categories):
            self.fail("github-pinned-profile-integrity", "duplicate-failure-mode-category")
        for row in coverage:
            for field in ("providerNeutralCategory", "provingFixture", "provingCondition"):
                value = row.get(field)
                if value is None or not str(value).strip():
                    self.fail("github-pinned-profile-integrity", f"missing-failure-mode-field field={field}")
            if f"- `{row['providerNeutralCategory']}`" not in catalog:
                self.fail("github-pinned-profile-integrity", "orphaned-failure-mode-category")

    def run(self) -> int:
        self.report_dir.mkdir(parents=True, exist_ok=True)
        self.write_report("discovered", None, None)

        for relative_path in REQUIRED_INPUTS:
            self.assert_required_input(relative_path)

        self.assert_provider_hermetic_status_derivation()

        manifest = json.loads((self.repository_root / MANIFEST_PATH).read_text(encoding="utf-8"))
        fixtures = json.loads((self.repository_root / CLASSIFICATION_FIXTURE_PATH).read_text(encoding="utf-8"))

        self.assert_manifest_integrity(manifest)
        self.add_result("forgejo-manifest-integrity", "passed", "none", 0)

        self.assert_snapshot_coverage(manifest)
        self.add_result("forgejo-snapshot-coverage", "passed", "none", 0)

        self.assert_drift_classification_fixtures(fixtures)
        self.add_result("forgejo-drift-classification", "passed", "none", 0)

        sanitized_proc = subprocess.run(
            [
                "python3",
                "-B",
                "tests/tools/forgejo-drift/write_sanitized_forgejo_drift_report.py",
                "--output-path",
                "_bmad-output/gates/nightly-drift/sanitized-forgejo-drift.json",
            ],
            check=False,
        )
        if sanitized_proc.returncode != 0 or not self.sanitized_report_path.is_file():
            self.fail("forgejo-sanitized-report", "missing-sanitized-report")

        sanitized_report = json.loads(self.sanitized_report_path.read_text(encoding="utf-8"))
        self.assert_sanitized_report(sanitized_report)
        self.add_result("forgejo-sanitized-report", "passed", "none", 0)

        github_profile = json.loads((self.repository_root / GITHUB_PROFILE_PATH).read_text(encoding="utf-8"))
        self.assert_github_pinned_profile(github_profile)
        self.add_result("github-pinned-profile-integrity", "passed", "none", 0)

        self.add_result("credentialed-live-provider-evidence", "not_run", "informational", 0)
        self.write_report("passed", manifest, sanitized_report)
        return 0


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Run Folders nightly provider drift gates.")
    parser.add_argument(
        "--provider-profile",
        choices=("pinned-snapshots", "latest-supported"),
        default="pinned-snapshots",
    )
    args = parser.parse_args(argv)
    repository_root = Path(__file__).resolve().parents[2]
    if Path.cwd().resolve() != repository_root:
        print(f"NIGHTLY-DRIFT-FAILED: run from repository root ({repository_root})", file=sys.stderr, flush=True)
        return 1
    return NightlyDriftGate(repository_root, args.provider_profile).run()


if __name__ == "__main__":
    raise SystemExit(main())
