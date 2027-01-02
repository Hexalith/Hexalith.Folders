#!/usr/bin/env python3
"""Run complete delegated test projects for Hexalith.Folders CI hooks."""

from __future__ import annotations

import argparse
from pathlib import Path
import re
import subprocess
import sys

ALLOWED_PROJECTS = (
    "Hexalith.Folders.Contracts.Tests",
    "Hexalith.Folders.Client.Tests",
    "Hexalith.Folders.Tests",
    "Hexalith.Folders.Server.Tests",
    "Hexalith.Folders.AppHost.Tests",
    "Hexalith.Folders.UI.E2E.Tests",
)

KEYCLOAK_POM_REL = "references/Hexalith.Platform/infrastructure/keycloak-workload-binding/pom.xml"
KEYCLOAK_JAR_REL = (
    "references/Hexalith.Platform/infrastructure/keycloak-workload-binding/target/"
    "keycloak-workload-binding-1.0.0-SNAPSHOT.jar"
)


def fail(message: str) -> None:
    print(f"[complete-project-tests] {message}", file=sys.stderr, flush=True)
    raise SystemExit(1)


def assert_repository_root_cwd() -> Path:
    repository_root = Path(__file__).resolve().parents[2]
    if Path.cwd().resolve() != repository_root:
        fail(f"Run this hook script from the repository root ({repository_root}).")
    return repository_root


def parse_java_major(output: str, pattern: str, label: str) -> int:
    match = re.search(pattern, output, re.MULTILINE)
    if match is None:
        fail(f"Unable to parse {label} version (Java 21 or newer is required).")
    major = int(match.group(1))
    if major < 21:
        fail(f"Java 21 or newer is required for the Keycloak SPI provider; found {label} {major}.")
    return major


def ensure_keycloak_provider_jar(repository_root: Path) -> None:
    jar_path = repository_root / KEYCLOAK_JAR_REL
    if jar_path.is_file():
        return
    if not (repository_root / KEYCLOAK_POM_REL).is_file():
        fail(f"Platform Keycloak SPI pom.xml is missing: {KEYCLOAK_POM_REL}")

    javac = subprocess.run(
        ["javac", "-version"],
        capture_output=True,
        text=True,
        check=False,
    )
    if javac.returncode != 0:
        fail("A Java 21 or newer compiler (javac) is required to build the Keycloak SPI provider.")
    parse_java_major(javac.stdout + "\n" + javac.stderr, r"^javac\s+(\d+)", "javac")

    java = subprocess.run(
        ["java", "-version"],
        capture_output=True,
        text=True,
        check=False,
    )
    if java.returncode != 0:
        fail("A Java 21 or newer runtime (java) is required to build the Keycloak SPI provider.")
    parse_java_major(
        java.stdout + "\n" + java.stderr,
        r'^(?:openjdk|java)\s+(?:version\s+)?"?(\d+)',
        "java",
    )

    build = subprocess.run(
        [
            "mvn",
            "--batch-mode",
            "--no-transfer-progress",
            "-f",
            "references/Hexalith.Platform/infrastructure/keycloak-workload-binding/pom.xml",
            "package",
        ],
        check=False,
    )
    if build.returncode != 0:
        fail(f"Maven build of {KEYCLOAK_POM_REL} failed with exit code {build.returncode}.")
    if not jar_path.is_file():
        fail(f"Maven build did not produce {KEYCLOAK_JAR_REL}.")


ANSI_RE = re.compile(r"\x1b\[[0-9;]*[A-Za-z]")


def verify_summary(
    output: str,
    project_name: str,
    *,
    minimum_total: int = 1,
    expected_not_run: int = 0,
) -> None:
    clean_output = ANSI_RE.sub("", output)
    pattern = re.compile(
        r"^\s*"
        + re.escape(project_name)
        + r"\s+Total:\s*(?P<total>\d+),\s*Errors:\s*(?P<errors>\d+),\s*Failed:\s*(?P<failed>\d+),"
        + r"\s*Skipped:\s*(?P<skipped>\d+),\s*Not Run:\s*(?P<not_run>\d+)(?:,\s*Time:\s*\d+(?:\.\d+)?s)?\s*$",
        re.MULTILINE,
    )
    matches = list(pattern.finditer(clean_output))
    if len(matches) != 1:
        fail(f"{project_name} did not produce one unambiguous complete-project test summary (found {len(matches)}).")
    match = matches[0]
    total = int(match.group("total"))
    if total < minimum_total:
        fail(f"{project_name} executed {total} tests; expected at least {minimum_total}.")
    for counter in ("errors", "failed", "skipped"):
        if int(match.group(counter)) != 0:
            fail(f"{project_name} reported unsuccessful tests: {counter}={match.group(counter)}.")
    not_run = int(match.group("not_run"))
    if not_run != expected_not_run:
        fail(f"{project_name} reported Not Run={not_run}; expected {expected_not_run}.")


def handle_process_result(
    result: subprocess.CompletedProcess[str],
    project_name: str,
    *,
    minimum_total: int = 1,
    expected_not_run: int = 0,
) -> None:
    if result.stdout:
        sys.stdout.write(result.stdout)
        sys.stdout.flush()
    if result.returncode != 0:
        raise SystemExit(result.returncode)
    verify_summary(
        result.stdout,
        project_name,
        minimum_total=minimum_total,
        expected_not_run=expected_not_run,
    )


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Run a complete delegated Hexalith.Folders test project.")
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--project-name", choices=ALLOWED_PROJECTS)
    group.add_argument(
        "--keycloak-combined",
        action="store_true",
        help="Run both Server SDK and AppHost consumer-cohort Keycloak controls in one disposable Keycloak container.",
    )
    parser.add_argument(
        "--skip-keycloak",
        action="store_true",
        help="Skip the disposable Keycloak container step when running Server.Tests or AppHost.Tests (for use alongside --keycloak-combined).",
    )
    args = parser.parse_args(argv)

    repository_root = assert_repository_root_cwd()
    if args.keycloak_combined:
        server_assembly = (
            repository_root
            / "tests"
            / "Hexalith.Folders.Server.Tests"
            / "bin"
            / "Release"
            / "net11.0"
            / "Hexalith.Folders.Server.Tests.dll"
        )
        apphost_assembly = (
            repository_root
            / "tests"
            / "Hexalith.Folders.AppHost.Tests"
            / "bin"
            / "Release"
            / "net11.0"
            / "Hexalith.Folders.AppHost.Tests.dll"
        )
        for label, asm in (
            ("Hexalith.Folders.Server.Tests", server_assembly),
            ("Hexalith.Folders.AppHost.Tests", apphost_assembly),
        ):
            if not asm.is_file():
                fail(f"Shared Release build output is missing for {label}.")
        ensure_keycloak_provider_jar(repository_root)
        combined_result = subprocess.run(
            [
                "python3",
                "-B",
                "references/Hexalith.Platform/infrastructure/keycloak-workload-binding/verify_component.py",
                "--sdk-assembly",
                "tests/Hexalith.Folders.Server.Tests/bin/Release/net11.0/Hexalith.Folders.Server.Tests.dll",
                "--apphost-assembly",
                "tests/Hexalith.Folders.AppHost.Tests/bin/Release/net11.0/Hexalith.Folders.AppHost.Tests.dll",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            check=False,
        )
        if combined_result.stdout:
            sys.stdout.write(combined_result.stdout)
            sys.stdout.flush()
        if combined_result.returncode != 0:
            raise SystemExit(combined_result.returncode)
        verify_summary(combined_result.stdout, "Hexalith.Folders.Server.Tests", minimum_total=11)
        verify_summary(combined_result.stdout, "Hexalith.Folders.AppHost.Tests", minimum_total=5)
        return 0

    assembly = (
        repository_root
        / "tests"
        / args.project_name
        / "bin"
        / "Release"
        / "net11.0"
        / f"{args.project_name}.dll"
    )
    if not assembly.is_file():
        fail(f"Shared Release build output is missing for {args.project_name}.")

    if args.project_name == "Hexalith.Folders.Contracts.Tests":
        result = subprocess.run(
            [
                "dotnet",
                "tests/Hexalith.Folders.Contracts.Tests/bin/Release/net11.0/Hexalith.Folders.Contracts.Tests.dll",
                "-noLogo",
                "-noColor",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            check=False,
        )
        handle_process_result(result, "Hexalith.Folders.Contracts.Tests")
    elif args.project_name == "Hexalith.Folders.Client.Tests":
        result = subprocess.run(
            [
                "dotnet",
                "tests/Hexalith.Folders.Client.Tests/bin/Release/net11.0/Hexalith.Folders.Client.Tests.dll",
                "-noLogo",
                "-noColor",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            check=False,
        )
        handle_process_result(result, "Hexalith.Folders.Client.Tests")
    elif args.project_name == "Hexalith.Folders.Tests":
        result = subprocess.run(
            [
                "dotnet",
                "tests/Hexalith.Folders.Tests/bin/Release/net11.0/Hexalith.Folders.Tests.dll",
                "-noLogo",
                "-noColor",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            check=False,
        )
        # Two explicit external-provider tests (Alpine smoke runs in nightly; operator live evidence is manual).
        handle_process_result(result, "Hexalith.Folders.Tests", expected_not_run=2)
    elif args.project_name == "Hexalith.Folders.UI.E2E.Tests":
        result = subprocess.run(
            [
                "dotnet",
                "tests/Hexalith.Folders.UI.E2E.Tests/bin/Release/net11.0/Hexalith.Folders.UI.E2E.Tests.dll",
                "-noLogo",
                "-noColor",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            check=False,
        )
        handle_process_result(result, "Hexalith.Folders.UI.E2E.Tests")
    elif args.project_name == "Hexalith.Folders.Server.Tests":
        server_result = subprocess.run(
            [
                "dotnet",
                "tests/Hexalith.Folders.Server.Tests/bin/Release/net11.0/Hexalith.Folders.Server.Tests.dll",
                "-noLogo",
                "-noColor",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            check=False,
        )
        # 11 explicit EnrolledWorkloadSourceBoundaryTests run against the live Keycloak SPI container.
        handle_process_result(server_result, "Hexalith.Folders.Server.Tests", expected_not_run=11)
        if not args.skip_keycloak:
            ensure_keycloak_provider_jar(repository_root)
            sdk_result = subprocess.run(
                [
                    "python3",
                    "-B",
                    "references/Hexalith.Platform/infrastructure/keycloak-workload-binding/verify_component.py",
                    "--sdk-assembly",
                    "tests/Hexalith.Folders.Server.Tests/bin/Release/net11.0/Hexalith.Folders.Server.Tests.dll",
                ],
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
                check=False,
            )
            handle_process_result(sdk_result, "Hexalith.Folders.Server.Tests", minimum_total=11)
    elif args.project_name == "Hexalith.Folders.AppHost.Tests":
        model_result = subprocess.run(
            [
                "dotnet",
                "tests/Hexalith.Folders.AppHost.Tests/bin/Release/net11.0/Hexalith.Folders.AppHost.Tests.dll",
                "-noLogo",
                "-noColor",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            check=False,
        )
        # 20 explicit tests: 6 Keycloak workload-enrollment cases (5 run via verify_component.py),
        # 1 FR58 live round-trip gate, 6 Aspire durability acceptance tests, 4 cross-process topology tests,
        # the deployed confidential safety qualification and two independent readiness scenarios.
        handle_process_result(model_result, "Hexalith.Folders.AppHost.Tests", expected_not_run=20)
        if not args.skip_keycloak:
            ensure_keycloak_provider_jar(repository_root)
            cohort_result = subprocess.run(
                [
                    "python3",
                    "-B",
                    "references/Hexalith.Platform/infrastructure/keycloak-workload-binding/verify_component.py",
                    "--apphost-assembly",
                    "tests/Hexalith.Folders.AppHost.Tests/bin/Release/net11.0/Hexalith.Folders.AppHost.Tests.dll",
                ],
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
                check=False,
            )
            handle_process_result(cohort_result, "Hexalith.Folders.AppHost.Tests", minimum_total=5)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
