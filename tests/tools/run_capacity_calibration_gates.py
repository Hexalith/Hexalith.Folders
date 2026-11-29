#!/usr/bin/env python3
"""Run the Folders measured capacity calibration gate against shared Release build outputs."""

from __future__ import annotations

import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
from typing import Any

CATEGORIES = [
    "harness-build-output",
    "release-calibration-run",
    "calibration-artifacts",
    "evidence-shape",
    "target-comparison",
    "metadata-only-report",
]

REQUIRED_STEPS = [
    "prepare_workspace",
    "acquire_workspace_lock",
    "mutate_workspace_file",
    "commit_workspace",
    "read_workspace_status",
]

LOAD_PROJECT_PATH = "tests/load/Hexalith.Folders.LoadTests.csproj"
REQUIRED_INPUTS = (
    LOAD_PROJECT_PATH,
    "tests/load/Scenarios/LifecycleCapacityProfile.cs",
    "tests/load/Scenarios/LifecycleCapacityScenario.cs",
    "tests/load/Scenarios/LifecycleCapacityEvidenceWriter.cs",
    "tests/load/Scenarios/LifecycleCapacityRunRecorder.cs",
    "docs/exit-criteria/c1-capacity.md",
    "docs/exit-criteria/c2-freshness.md",
    "docs/exit-criteria/c5-scalability-quantifiers.md",
    "docs/exit-criteria/c0-c13-governance-evidence.yaml",
    "docs/operations/capacity-calibration.md",
)

GATE_REL_PATH = "_bmad-output/gates/capacity-calibration"
LATEST_REPORT_REL = f"{GATE_REL_PATH}/latest.json"
CALIBRATION_REPORT_REL = f"{GATE_REL_PATH}/reports"
EVIDENCE_REL = f"{GATE_REL_PATH}/reports/lifecycle-capacity-evidence.json"

ABS_START_RE = re.compile(r"^(?:[A-Za-z]:[\\/]|/|\\\\)")
ABS_EMBEDDED_RE = re.compile(
    r"(?:[A-Za-z]:[\\/]|(?<![\w.])/(?:home|root|Users|var|etc|tmp|mnt|opt)[\\/]|\\\\[^\\]+\\)"
)
UNSAFE_DIAG_RE = re.compile(
    r"secrets\.|authorization:|bearer\s+|access_token|refresh_token|api[_-]?key|"
    r"password\s*=|token\s*=|BEGIN [A-Z ]*PRIVATE KEY|diff --git|raw file contents|"
    r"provider payload|environment dump|local absolute path|stack trace|https?://",
    re.IGNORECASE,
)
UNSAFE_REPORT_LINE_RE = re.compile(
    r"secrets\.|authorization:|bearer\s+|access_token|refresh_token|api[_-]?key|"
    r"password\s*=|token\s*=|BEGIN [A-Z ]*PRIVATE KEY|diff --git",
    re.IGNORECASE,
)
PLACEHOLDER_RE = re.compile(r"\bTBD\b|\blater\b|prose-only", re.IGNORECASE)
TFM_RE = re.compile(r"[\\/]net\d+\.\d+(?:-[\w]+)?[\\/]")
SHA40_RE = re.compile(r"^[0-9a-fA-F]{40}$")


class CalibrationGate:
    def __init__(self, repository_root: Path, source_commit: str) -> None:
        self.repository_root = repository_root
        self.source_commit = source_commit
        self.report_dir = repository_root / GATE_REL_PATH
        self.latest_report_path = repository_root / LATEST_REPORT_REL
        self.results: list[dict[str, Any]] = []
        self.started = time.monotonic()

    def elapsed_ms(self) -> int:
        return int((time.monotonic() - self.started) * 1000)

    def write_report(self, status: str, evidence: dict[str, Any] | None, exit_code: int = 0) -> None:
        payload: dict[str, Any] = {
            "gate": "capacity-calibration",
            "status": status,
            "exit_code": exit_code,
            "report_path": LATEST_REPORT_REL,
            "diagnostic_policy": "metadata-only",
            "categories": CATEGORIES,
            "profile_name": "release-calibration",
            "run_id": "capacity-calibration",
            "source_commit": self.source_commit,
            "required_measured_steps": REQUIRED_STEPS,
            "evidence_path": EVIDENCE_REL,
            "calibration_report_path": CALIBRATION_REPORT_REL,
            "c1_artifact_path": "docs/exit-criteria/c1-capacity.md",
            "c2_artifact_path": "docs/exit-criteria/c2-freshness.md",
            "c5_artifact_path": "docs/exit-criteria/c5-scalability-quantifiers.md",
            "results": self.results,
            "elapsed_ms": self.elapsed_ms(),
        }
        if evidence is not None:
            payload["hardware_profile"] = evidence.get("hardware_profile")
            payload["measured_steps"] = list(evidence.get("measured_steps") or [])
            payload["observed_step_counts"] = evidence.get("observed_step_counts")
            payload["observed_counts"] = evidence.get("observed_counts")
            payload["result_codes"] = evidence.get("result_codes")
            payload["scenario_names"] = list(evidence.get("scenario_names") or [])
            payload["result_artifact_paths"] = list(evidence.get("result_artifact_paths") or [])
            payload["latency_stats"] = evidence.get("step_latency_statistics")
            payload["throughput"] = evidence.get("throughput")
            payload["freshness_observations"] = evidence.get("freshness_observations")
            payload["target_comparison"] = evidence.get("target_comparison")
        self.latest_report_path.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")

    def add_result(self, category: str, status: str, exit_code: int) -> None:
        self.results.append({"category": category, "status": status, "exit_code": exit_code})

    def fail(self, category: str, reason: str, exit_code: int = 1) -> None:
        self.add_result(category, "failed", exit_code)
        self.write_report("failed", None, exit_code)
        print(f"CAPACITY-CALIBRATION-FAILED: category={category} reason={reason}", file=sys.stderr, flush=True)
        raise SystemExit(exit_code)

    def assert_required_input(self, relative_path: str) -> None:
        if not (self.repository_root / relative_path).exists():
            self.fail("calibration-artifacts", f"missing-input path={relative_path}")

    def assert_load_harness_assembly(self) -> None:
        bin_dir = self.repository_root / "tests" / "load" / "bin"
        found = False
        if bin_dir.is_dir():
            for path in bin_dir.rglob("Hexalith.Folders.LoadTests.dll"):
                if path.is_file() and TFM_RE.search(str(path)):
                    found = True
                    break
        if not found:
            self.fail("harness-build-output", "missing-load-harness-assembly")
        self.add_result("harness-build-output", "passed", 0)

    def assert_repository_relative_path(self, path_value: str, category: str) -> None:
        if os.path.isabs(path_value) or re.match(r"^[A-Za-z]:[\\/]", path_value) or path_value.startswith("\\\\"):
            self.fail(category, "absolute-artifact-path")
        if ".." in path_value:
            self.fail(category, "parent-directory-artifact-path")

    def assert_metadata_only_string(self, value: str, category: str) -> None:
        if ABS_START_RE.search(value) or ABS_EMBEDDED_RE.search(value):
            self.fail(category, "absolute-path-diagnostic")
        if UNSAFE_DIAG_RE.search(value):
            self.fail(category, "unsafe-diagnostic-field")

    def assert_metadata_only_json(self, node: Any, category: str) -> None:
        if node is None or isinstance(node, (bool, int, float)):
            return
        if isinstance(node, str):
            self.assert_metadata_only_string(node, category)
            return
        if isinstance(node, list):
            for item in node:
                self.assert_metadata_only_json(item, category)
            return
        if isinstance(node, dict):
            for value in node.values():
                self.assert_metadata_only_json(value, category)

    def assert_calibration_document(self, relative_path: str, criterion: str) -> None:
        text = (self.repository_root / relative_path).read_text(encoding="utf-8")
        text_lower = text.lower()
        for required in (
            "status:",
            "decision owner:",
            "approval authority:",
            "last reviewed:",
            "Run command",
            "Evidence path",
            "Rollback or recalibration rule",
        ):
            if required.lower() not in text_lower:
                self.fail("calibration-artifacts", f"missing-document-field criterion={criterion} field={required}")
        if PLACEHOLDER_RE.search(text):
            self.fail("calibration-artifacts", f"placeholder-target criterion={criterion}")
        if criterion == "C1":
            for target in (
                "Maximum concurrent tenants | 4",
                "Folders per tenant | 2",
                "Active workspaces per tenant | 2",
                "Concurrent agent tasks per tenant | 2",
            ):
                if target not in text:
                    self.fail("calibration-artifacts", f"missing-numeric-target criterion=C1 target={target}")
        if criterion == "C2" and "Maximum commit-to-status-read freshness lag | 500" not in text:
            self.fail("calibration-artifacts", "missing-c2-freshness-value")
        if criterion == "C5":
            for target in (
                "Tenant scale units | 4",
                "Folder scale units per tenant | 2",
                "Workspace scale units per tenant | 2",
                "Agent task scale units per tenant | 2",
                "Minimum lifecycle iteration rate | 1",
            ):
                if target not in text:
                    self.fail("calibration-artifacts", f"missing-c5-quantifier target={target}")

    def assert_governance_evidence(self) -> None:
        governance = (self.repository_root / "docs/exit-criteria/c0-c13-governance-evidence.yaml").read_text(
            encoding="utf-8"
        )
        if "\t" in governance:
            self.fail("calibration-artifacts", "malformed-governance-yaml-tab-indentation")
        for expected in (
            "artifact_path: docs/exit-criteria/c1-capacity.md",
            "artifact_path: docs/exit-criteria/c2-freshness.md",
            "artifact_path: docs/exit-criteria/c5-scalability-quantifiers.md",
            "run-capacity-calibration-gates",
        ):
            if expected not in governance:
                self.fail("calibration-artifacts", f"governance-evidence-drift expected={expected}")

    def assert_no_recursive_submodule_setup(self) -> None:
        recursive_token = "--" + "recursive"
        recurse_submodules_token = "--" + "recurse-submodules"
        for relative_path in (
            ".github/workflows/release.yml",
            "docs/operations/capacity-calibration.md",
            "tests/load/README.md",
            "docs/exit-criteria/c0-c13-governance-evidence.yaml",
        ):
            full_path = self.repository_root / relative_path
            if not full_path.is_file():
                continue
            content_lower = full_path.read_text(encoding="utf-8").lower()
            if recursive_token in content_lower or recurse_submodules_token in content_lower:
                self.fail("calibration-artifacts", f"recursive-submodule-setup path={relative_path}")

    def assert_metadata_only_report_files(self) -> None:
        reports_dir = self.repository_root / CALIBRATION_REPORT_REL
        if not reports_dir.is_dir():
            return
        for path in sorted(reports_dir.iterdir()):
            if not path.is_file():
                continue
            if path.suffix.lower() not in {".txt", ".md"} or path.name.startswith("nbomber-log-"):
                continue
            for line in path.read_text(encoding="utf-8").splitlines():
                if not line.strip():
                    continue
                if ABS_EMBEDDED_RE.search(line):
                    self.fail("metadata-only-report", "absolute-path-in-report")
                if UNSAFE_REPORT_LINE_RE.search(line):
                    self.fail("metadata-only-report", "unsafe-diagnostic-in-report")

    def read_evidence(self) -> dict[str, Any]:
        full_path = self.repository_root / EVIDENCE_REL
        if not full_path.is_file():
            self.fail("evidence-shape", "missing-calibration-evidence")
        try:
            data = json.loads(full_path.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            self.fail("evidence-shape", "malformed-evidence-json")
        if not isinstance(data, dict):
            self.fail("evidence-shape", "malformed-evidence-json")
        return data

    def assert_numeric_comparison(self, comparison: Any, name: str) -> None:
        if not isinstance(comparison, dict):
            self.fail("target-comparison", f"missing-target-comparison name={name}")
        target = comparison.get("target")
        observed = comparison.get("observed")
        if target is None or observed is None:
            self.fail("target-comparison", f"non-numeric-target name={name}")
        target_f = float(target)
        observed_f = float(observed)
        if target_f <= 0 or observed_f < 0:
            self.fail("target-comparison", f"unsafe-target-value name={name}")
        if comparison.get("passed") is not True:
            self.fail("target-comparison", f"threshold-mismatch name={name}")

    def assert_evidence_shape(self, evidence: dict[str, Any]) -> None:
        if evidence.get("profile_name") != "release-calibration":
            self.fail("evidence-shape", "profile-name-drift")
        if evidence.get("thresholds") != "release_calibrated":
            self.fail("evidence-shape", "threshold-posture-drift")
        git_commit = str(evidence.get("git_commit") or "")
        if git_commit != self.source_commit or SHA40_RE.fullmatch(git_commit) is None:
            self.fail("evidence-shape", "stale-source-commit")
        hw = evidence.get("hardware_profile")
        if not isinstance(hw, dict) or hw.get("target_hardware_profile") is None:
            self.fail("evidence-shape", "missing-hardware-profile")
        if "folder_workspace_full_lifecycle" not in (evidence.get("scenario_names") or []):
            self.fail("evidence-shape", "missing-lifecycle-scenario")

        measured_steps = evidence.get("measured_steps") or []
        observed_step_counts = evidence.get("observed_step_counts") or {}
        latency_stats = evidence.get("step_latency_statistics") or {}
        for step in REQUIRED_STEPS:
            if step not in measured_steps:
                self.fail("evidence-shape", f"missing-measured-step step={step}")
            count = observed_step_counts.get(step)
            if count is None or int(count) < 1:
                self.fail("evidence-shape", f"zero-or-partial-step-execution step={step}")
            stat = latency_stats.get(step)
            if not isinstance(stat, dict) or int(stat.get("count") or 0) < 1:
                self.fail("evidence-shape", f"missing-latency-stat step={step}")

        observed_counts = evidence.get("observed_counts") or {}
        for field in (
            "tenant_count",
            "folder_count",
            "workspace_count",
            "task_count",
            "operation_count",
            "idempotency_key_count",
        ):
            value = observed_counts.get(field)
            if value is None or int(value) < 1:
                self.fail("evidence-shape", f"missing-observed-count field={field}")

        throughput = evidence.get("throughput") or {}
        rate = throughput.get("lifecycle_iterations_per_second")
        if rate is None or float(rate) < 1.0:
            self.fail("evidence-shape", "missing-throughput-rate")

        freshness = (evidence.get("freshness_observations") or {}).get("commit_to_status_read_ms") or {}
        p95 = freshness.get("p95_ms")
        if p95 is None or float(p95) > 500.0:
            self.fail("evidence-shape", "missing-c2-freshness-observation")

        for path_value in evidence.get("result_artifact_paths") or []:
            self.assert_repository_relative_path(str(path_value), "evidence-shape")

    def assert_target_comparison(self, evidence: dict[str, Any]) -> None:
        tc = evidence.get("target_comparison") or {}
        c1 = tc.get("c1") or {}
        for name in (
            "max_concurrent_tenants",
            "folders_per_tenant",
            "active_workspaces_per_tenant",
            "concurrent_agent_tasks_per_tenant",
        ):
            self.assert_numeric_comparison(c1.get(name), f"c1.{name}")

        c2 = tc.get("c2") or {}
        self.assert_numeric_comparison(
            c2.get("max_commit_to_status_read_freshness_ms"),
            "c2.max_commit_to_status_read_freshness_ms",
        )

        c5 = tc.get("c5") or {}
        for name in (
            "tenant_scale_units",
            "folder_scale_units_per_tenant",
            "workspace_scale_units_per_tenant",
            "agent_task_scale_units_per_tenant",
            "minimum_lifecycle_iterations_per_second",
        ):
            self.assert_numeric_comparison(c5.get(name), f"c5.{name}")
        self.add_result("target-comparison", "passed", 0)

    def run(self) -> int:
        try:
            self.report_dir.mkdir(parents=True, exist_ok=True)
            self.write_report("discovered", None)

            for relative_path in REQUIRED_INPUTS:
                self.assert_required_input(relative_path)

            self.assert_calibration_document("docs/exit-criteria/c1-capacity.md", "C1")
            self.assert_calibration_document("docs/exit-criteria/c2-freshness.md", "C2")
            self.assert_calibration_document("docs/exit-criteria/c5-scalability-quantifiers.md", "C5")
            self.assert_governance_evidence()
            self.assert_no_recursive_submodule_setup()
            self.add_result("calibration-artifacts", "passed", 0)

            self.assert_load_harness_assembly()

            print("CAPACITY-CALIBRATION category=release-calibration-run status=running", flush=True)
            run_proc = subprocess.run(
                [
                    "dotnet",
                    "run",
                    "--no-build",
                    "--configuration",
                    "Release",
                    "--project",
                    "tests/load/Hexalith.Folders.LoadTests.csproj",
                    "--",
                    "--profile",
                    "release-calibration",
                    "--run-id",
                    "capacity-calibration",
                    "--report-folder",
                    "_bmad-output/gates/capacity-calibration/reports",
                ],
                check=False,
            )
            if run_proc.returncode != 0:
                self.add_result("release-calibration-run", "failed", run_proc.returncode)
                self.write_report("failed", None, run_proc.returncode)
                return run_proc.returncode
            self.add_result("release-calibration-run", "passed", 0)

            evidence = self.read_evidence()
            self.assert_evidence_shape(evidence)
            self.add_result("evidence-shape", "passed", 0)
            self.assert_target_comparison(evidence)

            self.write_report("validating", evidence)
            report = json.loads(self.latest_report_path.read_text(encoding="utf-8"))
            self.assert_metadata_only_json(evidence, "metadata-only-report")
            self.assert_metadata_only_json(report, "metadata-only-report")
            self.assert_metadata_only_report_files()
            self.add_result("metadata-only-report", "passed", 0)

            self.write_report("passed", evidence)
            print("CAPACITY-CALIBRATION status=passed", flush=True)
            return 0
        except SystemExit:
            raise
        except Exception as error:
            if not any(row.get("status") == "failed" for row in self.results):
                self.add_result("evidence-shape", "failed", 1)
                self.write_report("failed", None, 1)
                print(
                    f"CAPACITY-CALIBRATION-FAILED: reason=unexpected-failure type={type(error).__name__}",
                    file=sys.stderr,
                    flush=True,
                )
            return 1


def main() -> int:
    if shutil.which("dotnet") is None:
        print(
            "CAPACITY-CALIBRATION-PREREQUISITE-DRIFT: dotnet SDK not found on PATH. "
            "Install .NET SDK per global.json before running the capacity calibration gate.",
            file=sys.stderr,
            flush=True,
        )
        return 1

    repository_root = Path(__file__).resolve().parents[2]
    if Path.cwd().resolve() != repository_root:
        print(f"CAPACITY-CALIBRATION-FAILED: run from repository root ({repository_root})", file=sys.stderr, flush=True)
        return 1
    rev = subprocess.run(
        ["git", "rev-parse", "HEAD"],
        capture_output=True,
        text=True,
        check=False,
    )
    source_commit = rev.stdout.strip() if rev.returncode == 0 else ""
    return CalibrationGate(repository_root, source_commit).run()


if __name__ == "__main__":
    raise SystemExit(main())
