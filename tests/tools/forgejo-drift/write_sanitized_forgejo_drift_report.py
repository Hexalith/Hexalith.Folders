#!/usr/bin/env python3
"""Write a sanitized Forgejo drift metadata report and fail on forbidden leak markers."""

from __future__ import annotations

import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import sys

FORBIDDEN_MARKERS = (
    "access_" + "to" + "ken=",
    "to" + "ken=",
    "gh" + "p_",
    "-----" + "BEGIN",
    "us" + "er:",
    "@" + "forgejo",
    "cust" + "omer",
    "private" + "-instance",
    "owner" + "-secret",
    "repo" + "-secret",
    "diff " + "--git",
)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Generate a sanitized Forgejo drift report.")
    parser.add_argument("--repository-root", default="")
    parser.add_argument("--output-path", default="")
    args = parser.parse_args(argv)

    if args.repository_root.strip():
        repository_root = Path(args.repository_root).resolve()
    else:
        repository_root = Path(__file__).resolve().parents[3]

    if args.output_path.strip():
        output_path = Path(args.output_path)
    else:
        output_path = repository_root / "artifacts" / "forgejo-drift" / "forgejo-drift-report.json"

    manifest_path = repository_root / "tests" / "contracts" / "forgejo" / "supported-versions.json"
    fixture_path = repository_root / "tests" / "tools" / "forgejo-drift" / "classification-fixtures.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    fixtures = json.loads(fixture_path.read_text(encoding="utf-8"))

    scan_roots = (
        repository_root / "tests" / "contracts" / "forgejo",
        repository_root / "tests" / "tools" / "forgejo-drift",
    )
    files: list[Path] = []
    for root in scan_roots:
        for path in sorted(root.rglob("*")):
            if path.is_file():
                files.append(path)

    violations: list[dict[str, str]] = []
    for file_path in files:
        text_lower = file_path.read_text(encoding="utf-8").lower()
        rel_path = os.path.relpath(file_path, repository_root).replace("\\", "/")
        for marker in FORBIDDEN_MARKERS:
            if marker.lower() in text_lower:
                violations.append({"path": rel_path, "marker": marker})

    if violations:
        print(json.dumps(violations, indent=2), flush=True)
        print("Forgejo drift artifact redaction scan failed.", file=sys.stderr, flush=True)
        return 1

    versions: list[dict[str, object]] = []
    for entry in manifest["entries"]:
        snapshot_rel = entry["snapshotPath"]
        snapshot_path = repository_root / snapshot_rel
        if not snapshot_path.is_file():
            print(f"Pinned Forgejo snapshot is missing: {snapshot_rel}", file=sys.stderr, flush=True)
            return 1
        snapshot = json.loads(snapshot_path.read_text(encoding="utf-8"))
        versions.append(
            {
                "providerVersion": entry["version"],
                "supportClass": entry["supportClass"],
                "snapshotPath": snapshot_rel,
                "snapshotVersion": snapshot["info"]["version"],
                "fixtureSet": "pinned-openapi-v1",
                "driftClassification": entry["expectedApiCompatibilityPosture"],
            }
        )

    report = {
        "schemaVersion": "forgejo-drift-report-v1",
        "generatedAtUtc": datetime.now(timezone.utc).isoformat().replace("+00:00", "Z"),
        "provider": "forgejo",
        "fixtureSet": "tests/contracts/forgejo",
        "versions": versions,
        "classificationFixtures": len(fixtures["fixtures"]),
        "redactionScan": {
            "status": "passed",
            "filesScanned": len(files),
        },
        "artifactRetention": {
            "status": "sanitized-metadata-only",
            "rawSchemaDiffsRetained": False,
        },
        "liveDriftCheck": {
            "status": "ci-scheduled",
            "localBuildImpact": "none",
            "credentialsRequired": False,
        },
    }

    output_path.parent.mkdir(parents=True, exist_ok=True)
    output_path.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(f"Forgejo drift report written to {output_path}", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
