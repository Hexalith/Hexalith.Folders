#!/usr/bin/env python3
"""Run the Folders capacity smoke CI gate against shared Release build outputs."""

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
    "harness-self-check",
    "quick-lifecycle-smoke",
    "evidence-shape",
    "non-production-thresholds",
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
LOAD_README_PATH = "tests/load/README.md"
REQUIRED_INPUTS = (
    LOAD_PROJECT_PATH,
    LOAD_README_PATH,
    "tests/load/Scenarios/LifecycleCapacityScenario.cs",
    "tests/load/Scenarios/LifecycleCapacityEvidenceWriter.cs",
    "tests/load/Scenarios/LifecycleCapacityRunRecorder.cs",
)

GATE_REL_PATH = "_bmad-output/gates/capacity-smoke-ci"
LATEST_REPORT_REL = f"{GATE_REL_PATH}/latest.json"
SELF_CHECK_REL = f"{GATE_REL_PATH}/self-check"
SMOKE_REPORT_REL = f"{GATE_REL_PATH}/reports"
EVIDENCE_REL = f"{GATE_REL_PATH}/reports/lifecycle-capacity-evidence.json"

ABS_PATH_RE = re.compile(r"^(?:[A-Za-z]:[\\/]|/|\\\\)")
UNSAFE_DIAG_RE = re.compile(
    r"secrets\.|authorization:|bearer\s+|access_token|refresh_token|diff --git|"
    r"raw file contents|provider payload|environment dump|local absolute path|"
    r"stack trace|cache-key-value|https?://",
    re.IGNORECASE,
)
TFM_RE = re.compile(r"[\\/]net\d+\.\d+(?:-[\w]+)?[\\/]")
FORBIDDEN_THRESHOLD_TERMS = (
    "p95",
    "throughput",
    "concurrent tenant",
    "c1 target",
    "c2 target",
    "c5 target",
    "target hardware",
)


class SmokeGate:
    def __init__(self, repository_root: Path) -> None:
        self.repository_root = repository_root
        self.report_dir = repository_root / GATE_REL_PATH
        self.latest_report_path = repository_root / LATEST_REPORT_REL
        self.results: list[dict[str, Any]] = []
        self.started = time.monotonic()

    def elapsed_ms(self) -> int:
        return int((time.monotonic() - self.started) * 1000)

    def write_report(self, status: str, evidence: dict[str, Any] | None) -> None:
        payload: dict[str, Any] = {
            "gate": "capacity-smoke-ci",
            "status": status,
            "report_path": LATEST_REPORT_REL,
            "diagnostic_policy": "metadata-only",
            "categories": CATEGORIES,
            "profile_name": "quick",
            "run_id": "capacity-smoke-ci",
            "threshold_posture": "reference_pending",
            "required_measured_steps": REQUIRED_STEPS,
            "evidence_path": EVIDENCE_REL,
            "self_check_report_path": SELF_CHECK_REL,
            "smoke_report_path": SMOKE_REPORT_REL,
            "elapsed_ms": self.elapsed_ms(),
            "results": self.results,
        }
        if evidence is not None:
            payload["measured_steps"] = list(evidence.get("measured_steps") or [])
            payload["observed_step_counts"] = evidence.get("observed_step_counts")
            payload["observed_counts"] = evidence.get("observed_counts")
            payload["result_codes"] = evidence.get("result_codes")
            payload["scenario_names"] = list(evidence.get("scenario_names") or [])
            payload["result_artifact_paths"] = list(evidence.get("result_artifact_paths") or [])
        self.latest_report_path.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")

    def add_result(self, category: str, status: str, exit_code: int) -> None:
        self.results.append({"category": category, "status": status, "exit_code": exit_code})

    def fail(self, category: str, reason: str, exit_code: int = 1) -> None:
        self.add_result(category, "failed", exit_code)
        self.write_report("failed", None)
        print(f"CAPACITY-SMOKE-CI-FAILED: category={category} reason={reason}", file=sys.stderr, flush=True)
        raise SystemExit(exit_code)

    def assert_required_input(self, relative_path: str) -> None:
        if not (self.repository_root / relative_path).exists():
            self.fail("harness-self-check", f"missing-input path={relative_path}")

    def assert_load_harness_assembly(self) -> None:
        bin_dir = self.repository_root / "tests" / "load" / "bin"
        found = False
        if bin_dir.is_dir():
            for path in bin_dir.rglob("Hexalith.Folders.LoadTests.dll"):
                if path.is_file() and TFM_RE.search(str(path)):
                    found = True
                    break
        if not found:
            self.fail("harness-self-check", "missing-load-harness-assembly")

    def assert_metadata_only_string(self, value: str, category: str) -> None:
        if ABS_PATH_RE.search(value):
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

    def assert_repository_relative_path(self, path_value: str, category: str) -> None:
        if os.path.isabs(path_value) or re.match(r"^[A-Za-z]:[\\/]", path_value) or path_value.startswith("\\\\"):
            self.fail(category, "absolute-artifact-path")
        if ".." in path_value:
            self.fail(category, "parent-directory-artifact-path")

    def read_evidence(self) -> dict[str, Any]:
        full_path = self.repository_root / EVIDENCE_REL
        if not full_path.is_file():
            self.fail("evidence-shape", "missing-evidence-sidecar")
        try:
            data = json.loads(full_path.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            self.fail("evidence-shape", "malformed-evidence-json")
        if not isinstance(data, dict):
            self.fail("evidence-shape", "malformed-evidence-json")
        return data

    def assert_evidence_shape(self, evidence: dict[str, Any]) -> None:
        if evidence.get("profile_name") != "quick":
            self.fail("evidence-shape", "profile-name-drift")
        if "folder_workspace_full_lifecycle" not in (evidence.get("scenario_names") or []):
            self.fail("evidence-shape", "missing-lifecycle-scenario")

        measured_steps = evidence.get("measured_steps") or []
        observed_step_counts = evidence.get("observed_step_counts") or {}
        for step in REQUIRED_STEPS:
            if step not in measured_steps:
                self.fail("evidence-shape", f"missing-measured-step step={step}")
            count = observed_step_counts.get(step)
            if count is None or int(count) < 1:
                self.fail("evidence-shape", f"zero-or-partial-step-execution step={step}")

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

        result_codes = evidence.get("result_codes") or {}
        if result_codes.get("Accepted") is None or int(result_codes["Accepted"]) < 4:
            self.fail("evidence-shape", "missing-lifecycle-accepted-result-codes")
        if result_codes.get("Allowed") is None or int(result_codes["Allowed"]) < 1:
            self.fail("evidence-shape", "missing-status-allowed-result-code")

        for path_value in evidence.get("result_artifact_paths") or []:
            self.assert_repository_relative_path(str(path_value), "evidence-shape")

    def assert_non_production_thresholds(self, evidence: dict[str, Any]) -> None:
        if evidence.get("thresholds") != "reference_pending":
            self.fail("non-production-thresholds", "threshold-posture-drift")
        text_lower = json.dumps(evidence).lower()
        for forbidden in FORBIDDEN_THRESHOLD_TERMS:
            if forbidden in text_lower:
                self.fail("non-production-thresholds", "release-threshold-claim")
        if (time.monotonic() - self.started) > 300.0:
            self.fail("non-production-thresholds", "smoke-duration-sanity-limit")

    def run(self) -> int:
        if shutil.which("dotnet") is None:
            print(
                "CAPACITY-SMOKE-CI-PREREQUISITE-DRIFT: dotnet SDK not found on PATH. "
                "Install .NET SDK per global.json before running the capacity smoke CI gate.",
                file=sys.stderr,
                flush=True,
            )
            return 1

        self.report_dir.mkdir(parents=True, exist_ok=True)
        self.write_report("discovered", None)

        for relative_path in REQUIRED_INPUTS:
            self.assert_required_input(relative_path)
        self.assert_load_harness_assembly()

        print("CAPACITY-SMOKE-CI category=harness-self-check status=running", flush=True)
        self_check = subprocess.run(
            [
                "dotnet",
                "run",
                "--no-build",
                "--configuration",
                "Release",
                "--project",
                "tests/load/Hexalith.Folders.LoadTests.csproj",
                "--",
                "--self-check",
                "--profile",
                "quick",
                "--report-folder",
                "_bmad-output/gates/capacity-smoke-ci/self-check",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            check=False,
        )
        if self_check.returncode != 0:
            self.fail("harness-self-check", f"exit_code={self_check.returncode}", self_check.returncode)
        self.add_result("harness-self-check", "passed", 0)

        print("CAPACITY-SMOKE-CI category=quick-lifecycle-smoke status=running", flush=True)
        smoke = subprocess.run(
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
                "quick",
                "--run-id",
                "capacity-smoke-ci",
                "--report-folder",
                "_bmad-output/gates/capacity-smoke-ci/reports",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            check=False,
        )
        if smoke.returncode != 0:
            self.fail("quick-lifecycle-smoke", f"exit_code={smoke.returncode}", smoke.returncode)
        self.add_result("quick-lifecycle-smoke", "passed", 0)

        evidence = self.read_evidence()
        self.assert_evidence_shape(evidence)
        self.add_result("evidence-shape", "passed", 0)
        self.write_report("evidence-validated", evidence)

        self.assert_non_production_thresholds(evidence)
        self.add_result("non-production-thresholds", "passed", 0)

        self.assert_metadata_only_json(evidence, "metadata-only-report")
        self.write_report("passed", evidence)
        report = json.loads(self.latest_report_path.read_text(encoding="utf-8"))
        self.assert_metadata_only_json(report, "metadata-only-report")
        self.add_result("metadata-only-report", "passed", 0)
        self.write_report("passed", evidence)
        return 0


def main() -> int:
    repository_root = Path(__file__).resolve().parents[2]
    if Path.cwd().resolve() != repository_root:
        print(f"CAPACITY-SMOKE-CI-FAILED: run from repository root ({repository_root})", file=sys.stderr, flush=True)
        return 1
    return SmokeGate(repository_root).run()


if __name__ == "__main__":
    raise SystemExit(main())
