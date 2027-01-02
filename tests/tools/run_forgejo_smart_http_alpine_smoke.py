#!/usr/bin/env python3
"""Run the real Forgejo Alpine smart-HTTP TLS provider smoke against Forgejo 16.0.3 and 15.0.7."""

from __future__ import annotations

import argparse
import concurrent.futures
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import uuid

TEST_PROJECT_REL = "tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj"
TEST_OUTPUT_REL = "tests/Hexalith.Folders.Tests/bin/Release/net11.0/linux-musl-x64"
TEST_METHOD = (
    "Hexalith.Folders.Tests.Providers.Forgejo."
    "ForgejoSmartHttpGitTransportIntegrationTests."
    "AlpineTlsProfileReceivesExactPackAndRejectsPostAdvertisementStaleOld"
)
RUN_ID_RE = re.compile(r"^[a-f0-9]{32}$")
FINGERPRINT_RE = re.compile(r"=([0-9A-F:]+)$", re.MULTILINE)
TOKEN_RE = re.compile(r"created:\s+([a-f0-9]+)\s*$", re.MULTILINE)
SUMMARY_RE = re.compile(
    r"^\s*Hexalith\.Folders\.Tests\s+Total:\s*1,\s*Errors:\s*0,\s*Failed:\s*0,"
    r"\s*Skipped:\s*0,\s*Not Run:\s*0(?:,|\s*$)",
    re.IGNORECASE | re.MULTILINE,
)


def fail(message: str) -> None:
    print(f"[forgejo-alpine-smoke] {message}", file=sys.stderr, flush=True)
    raise SystemExit(1)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Run the real Forgejo Alpine smart-HTTP smoke.")
    parser.add_argument("--run-id", default=uuid.uuid4().hex)
    args = parser.parse_args(argv)
    run_id = args.run_id
    if RUN_ID_RE.fullmatch(run_id) is None:
        fail("RunId must be 32 lowercase hexadecimal characters.")

    repository_root = Path(__file__).resolve().parents[2]
    if Path.cwd().resolve() != repository_root:
        fail(f"Run this smoke script from the repository root ({repository_root}).")
    network_base = f"hxf-forgejo-smoke-{run_id}"
    temporary_directory = Path(tempfile.gettempdir()) / f"hxf-forgejo-smoke-{run_id}"
    certificate_path = temporary_directory / "cert.pem"
    key_path = temporary_directory / "key.pem"
    test_output = repository_root / TEST_OUTPUT_REL
    containers: list[str] = []
    networks: list[str] = []
    resource_lock = threading.Lock()
    docker_available = False

    try:
        temporary_directory.mkdir(parents=True, exist_ok=False)
        host_uid = str(os.getuid())
        host_gid = str(os.getgid())

        cert_proc = subprocess.run(
            [
                "openssl",
                "req",
                "-x509",
                "-newkey",
                "rsa:2048",
                "-sha256",
                "-nodes",
                "-days",
                "1",
                "-subj",
                "/CN=forgejo-smoke",
                "-addext",
                "subjectAltName=DNS:forgejo-smoke,DNS:localhost,IP:127.0.0.1",
                "-keyout",
                str(key_path),
                "-out",
                str(certificate_path),
            ],
            check=False,
        )
        if cert_proc.returncode != 0:
            fail(f"openssl req failed with exit code {cert_proc.returncode}.")

        fp_proc = subprocess.run(
            ["openssl", "x509", "-in", str(certificate_path), "-noout", "-fingerprint", "-sha256"],
            capture_output=True,
            text=True,
            check=False,
        )
        fp_match = FINGERPRINT_RE.search(fp_proc.stdout) if fp_proc.returncode == 0 else None
        if fp_match is None:
            fail("Could not calculate the smoke certificate fingerprint.")
        certificate_sha256 = fp_match.group(1).replace(":", "")

        version_proc = subprocess.run(
            ["docker", "version", "--format", "{{.Server.Version}}"],
            check=False,
        )
        if version_proc.returncode != 0:
            fail(f"docker version failed with exit code {version_proc.returncode}.")
        docker_available = True

        versions = ("16.0.3", "15.0.7")

        def build_tests() -> None:
            build_proc = subprocess.run(
                [
                    "dotnet",
                    "build",
                    "tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj",
                    "--configuration",
                    "Release",
                    "--runtime",
                    "linux-musl-x64",
                    "-p:MinVerVersionOverride=1.0.0",
                    "-p:UseHexalithProjectReferences=false",
                    "-warnaserror",
                ],
                check=False,
            )
            if build_proc.returncode != 0:
                fail(f"dotnet build failed with exit code {build_proc.returncode}.")

        def pull_image(image: str) -> None:
            pull_proc = subprocess.run(["docker", "pull", image], check=False)
            if pull_proc.returncode != 0:
                fail(f"docker pull {image} failed with exit code {pull_proc.returncode}.")

        with concurrent.futures.ThreadPoolExecutor(max_workers=len(versions) + 1) as prep_pool:
            prep_futures = [prep_pool.submit(build_tests)]
            for version in versions:
                prep_futures.append(prep_pool.submit(pull_image, f"code.forgejo.org/forgejo/forgejo:{version}"))
            for future in prep_futures:
                future.result()

        def run_version(version: str) -> str:
            version_slug = version.replace(".", "-")
            network_name = f"{network_base}-{version_slug}"
            container_name = f"hxf-forgejo-smoke-{version}-{run_id}"
            image = f"code.forgejo.org/forgejo/forgejo:{version}"

            net_proc = subprocess.run(["docker", "network", "create", network_name], check=False)
            if net_proc.returncode != 0:
                fail(f"docker network create {network_name} failed with exit code {net_proc.returncode}.")
            with resource_lock:
                networks.append(network_name)
                containers.append(container_name)

            run_proc = subprocess.run(
                [
                    "docker",
                    "run",
                    "--detach",
                    "--name",
                    container_name,
                    "--network",
                    network_name,
                    "--network-alias",
                    "forgejo-smoke",
                    "--volume",
                    f"{certificate_path}:/certs/cert.pem:ro",
                    "--volume",
                    f"{key_path}:/certs/key.pem:ro",
                    "--env",
                    f"USER_UID={host_uid}",
                    "--env",
                    f"USER_GID={host_gid}",
                    "--env",
                    "FORGEJO__database__DB_TYPE=sqlite3",
                    "--env",
                    "FORGEJO__server__PROTOCOL=https",
                    "--env",
                    "FORGEJO__server__CERT_FILE=/certs/cert.pem",
                    "--env",
                    "FORGEJO__server__KEY_FILE=/certs/key.pem",
                    "--env",
                    "FORGEJO__server__ROOT_URL=https://forgejo-smoke:3000/",
                    "--env",
                    "FORGEJO__server__HTTP_PORT=3000",
                    "--env",
                    "FORGEJO__server__DISABLE_SSH=true",
                    "--env",
                    "FORGEJO__security__INSTALL_LOCK=true",
                    image,
                ],
                check=False,
            )
            if run_proc.returncode != 0:
                fail(f"docker run {container_name} failed with exit code {run_proc.returncode}.")

            started = False
            for _ in range(120):
                logs_proc = subprocess.run(
                    ["docker", "logs", container_name],
                    stdout=subprocess.PIPE,
                    stderr=subprocess.STDOUT,
                    text=True,
                    check=False,
                )
                if "Starting new Web server" in logs_proc.stdout:
                    started = True
                    break
                time.sleep(0.5)

            if not started:
                fail(f"Forgejo {version} did not start within 60 seconds.")

            user_proc = subprocess.run(
                [
                    "docker",
                    "exec",
                    "--user",
                    "git",
                    container_name,
                    "forgejo",
                    "admin",
                    "user",
                    "create",
                    "--username",
                    "smoke-admin",
                    "--password",
                    "SmokePassword123!",
                    "--email",
                    "smoke@localhost.invalid",
                    "--admin",
                    "--must-change-password=false",
                ],
                check=False,
            )
            if user_proc.returncode != 0:
                fail(f"Forgejo {version} admin user creation failed with exit code {user_proc.returncode}.")

            token_proc = subprocess.run(
                [
                    "docker",
                    "exec",
                    "--user",
                    "git",
                    container_name,
                    "forgejo",
                    "admin",
                    "user",
                    "generate-access-token",
                    "--username",
                    "smoke-admin",
                    "--token-name",
                    "smoke",
                    "--scopes",
                    "all",
                ],
                capture_output=True,
                text=True,
                check=False,
            )
            token_match = TOKEN_RE.search(token_proc.stdout) if token_proc.returncode == 0 else None
            if token_match is None:
                fail(f"Forgejo {version} did not issue the isolated smoke token.")
            smoke_token = token_match.group(1)

            smoke_proc = subprocess.run(
                [
                    "docker",
                    "run",
                    "--rm",
                    "--user",
                    "app",
                    "--network",
                    network_name,
                    "--volume",
                    f"{test_output}:/app:ro",
                    "--volume",
                    f"{certificate_path}:/certs/cert.pem:ro",
                    "--workdir",
                    "/app",
                    "--env",
                    "SSL_CERT_FILE=/certs/cert.pem",
                    "--env",
                    "HEXALITH_FORGEJO_SMART_HTTP_BASE_URL=https://forgejo-smoke:3000/",
                    "--env",
                    f"HEXALITH_FORGEJO_SMART_HTTP_TOKEN={smoke_token}",
                    "--env",
                    f"HEXALITH_FORGEJO_SMART_HTTP_CERT_SHA256={certificate_sha256}",
                    "--env",
                    f"HEXALITH_FORGEJO_SMART_HTTP_VERSION={version}",
                    "mcr.microsoft.com/dotnet/aspnet:11.0-alpine",
                    "dotnet",
                    "Hexalith.Folders.Tests.dll",
                    "-noLogo",
                    "-noColor",
                    "-explicit",
                    "on",
                    "-method",
                    TEST_METHOD,
                ],
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
                check=False,
            )
            if smoke_proc.returncode != 0:
                if smoke_proc.stdout:
                    sys.stdout.write(smoke_proc.stdout)
                    sys.stdout.flush()
                fail(f"Forgejo {version} Alpine smart-HTTP smoke failed with exit code {smoke_proc.returncode}.")
            if SUMMARY_RE.search(smoke_proc.stdout) is None:
                if smoke_proc.stdout:
                    sys.stdout.write(smoke_proc.stdout)
                    sys.stdout.flush()
                fail(f"Forgejo {version} Alpine smart-HTTP smoke did not execute exactly one non-skipped test.")

            rm_proc = subprocess.run(["docker", "rm", "--force", container_name], check=False)
            if rm_proc.returncode != 0:
                fail(f"docker rm {container_name} failed with exit code {rm_proc.returncode}.")
            with resource_lock:
                containers.remove(container_name)
            return smoke_proc.stdout

        with concurrent.futures.ThreadPoolExecutor(max_workers=len(versions)) as run_pool:
            outputs = list(run_pool.map(run_version, versions))
        for output in outputs:
            if output:
                sys.stdout.write(output)
                sys.stdout.flush()
    finally:
        if docker_available:
            for container_name in list(containers):
                subprocess.run(
                    ["docker", "rm", "--force", container_name],
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    check=False,
                )
            for network_name in list(networks):
                subprocess.run(
                    ["docker", "network", "rm", network_name],
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    check=False,
                )
        if temporary_directory.exists():
            shutil.rmtree(temporary_directory, ignore_errors=True)

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
