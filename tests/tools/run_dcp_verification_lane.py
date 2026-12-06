#!/usr/bin/env python3
"""Run the reviewed, local DCP acceptance profile and print a metadata-only JSON receipt."""

from __future__ import annotations

import argparse
import ast
from dataclasses import dataclass
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import signal
import stat
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET


PROFILE = "story-11.15-baseline"
BUILDS = "references/Hexalith.Builds"
PLATFORM = "references/Hexalith.Platform"
FRONT_COMPOSER = "references/Hexalith.FrontComposer"
MEMORIES = "references/Hexalith.Memories"
EVENTSTORE = "references/Hexalith.EventStore"
TENANTS = "references/Hexalith.Tenants"
REQUIRED_OWNERS = {BUILDS, PLATFORM, FRONT_COMPOSER, MEMORIES, TENANTS, *(
    "references/Hexalith." + owner for owner in ("Commons", "EventStore", "McpCli", "PolymorphicSerializations")
)}
APPHOST = "src/Hexalith.Folders.AppHost"
ASSEMBLY = "Hexalith.Folders.AppHost.Tests"
TEST_ROOT = f"tests/{ASSEMBLY}"
TEST_CLASS = f"{ASSEMBLY}.FolderDurabilityAcceptanceTests"
KEYCLOAK = f"{PLATFORM}/infrastructure/keycloak-workload-binding"
LAUNCHER = f"{KEYCLOAK}/run_owned.py"
PROVIDER = f"{KEYCLOAK}/target/keycloak-workload-binding-1.0.0-SNAPSHOT.jar"
FRONT_PROJECT = f"{FRONT_COMPOSER}/src/Hexalith.FrontComposer.Contracts/Hexalith.FrontComposer.Contracts.csproj"
MEMORIES_SERVER = f"{MEMORIES}/src/Hexalith.Memories.Server/Hexalith.Memories.Server"
MEMORIES_COMPOSITION = f"{MEMORIES}/src/Hexalith.Memories.Aspire/HexalithMemoriesServerExtensions.cs"
EVENTSTORE_SECURITY = f"{EVENTSTORE}/src/Hexalith.EventStore.Aspire/HexalithEventStoreSecurityExtensions.cs"
FORGEJO_FIXTURE = f"{TEST_ROOT}/OperationalProviderFixture.cs"
LEASE_SECONDS = 900
SMALL_OUTPUT = 4 * 1024 * 1024
TEST_OUTPUT = 32 * 1024 * 1024
HEX40 = re.compile(r"[a-f0-9]{40}")
HEX64 = re.compile(r"[0-9a-fA-F]{64}")
VERSION = r"[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}"
OWNER_PATH = re.compile(r"references/Hexalith\.[A-Za-z][A-Za-z0-9.]{0,40}")
COUNT = re.compile(r"0|[1-9][0-9]{0,6}")
PID = r"[1-9][0-9]{0,9}"
IMAGE_ID = re.compile(r"sha256:[0-9a-f]{64}")
CONTAINER_ID = re.compile(r"[0-9a-f]{64}")
FIXTURE_NAME_PATTERN = r"folders-(?:durability|provider)-[0-9a-f]{16}"
FIXTURE_LABEL = "com.hexalith.folders.dcp-scenario"
STAGES = (
    "source-pins", "disposable-checkout", "composition-inputs", "dotnet-sdk",
    "frontcomposer-compatibility", "local-runtime-prerequisites", "folders-source-build",
    "memories-source-build", "platform-provider-build", "fresh-runtime-artifacts",
)
HOSTS = {
    "folders": "Hexalith.Folders.Server",
    "folders-workers": "Hexalith.Folders.Workers",
    "folders-workers-replica": "Hexalith.Folders.Workers",
    "eventstore": "Hexalith.Folders.EventStore",
}
COUNTS = {"total": 1, "passed": 1, "errors": 0, "failed": 0, "skipped": 0, "not-run": 0}
COMPONENTS = {
    "dapr-access-control": f"{APPHOST}/DaprComponents/accesscontrol.yaml",
    "dapr-resiliency": f"{APPHOST}/DaprComponents/resiliency.yaml",
    "dapr-state-store": f"{APPHOST}/DaprComponents/statestore.yaml",
    "dapr-pubsub": f"{APPHOST}/DaprComponents/pubsub.yaml",
    "dapr-memories-llm": f"{APPHOST}/DaprComponents/llm.memories.yaml",
    "dapr-memories-secretstore-definition": f"{APPHOST}/DaprComponents/secretstore.memories.yaml",
    "dapr-sentry": f"{TENANTS}/src/Hexalith.Tenants.AppHost/DaprComponents/sentry.yaml",
}
COMPOSITION = {
    **COMPONENTS,
    "apphost": f"{APPHOST}/Program.cs",
    "apphost-project": f"{APPHOST}/Hexalith.Folders.AppHost.csproj",
    "durability-fixture": f"{TEST_ROOT}/FolderDurabilityAcceptanceFixture.cs",
    "durability-tests": f"{TEST_ROOT}/FolderDurabilityAcceptanceTests.cs",
    "forgejo-fixture": FORGEJO_FIXTURE,
    "human-jwt-keycloak-realm-template": f"{APPHOST}/KeycloakRealms/hexalith-realm.json",
    "human-jwt-keycloak-wiring": EVENTSTORE_SECURITY,
    "human-jwt-keycloak-fixture-config": f"{TEST_ROOT}/FolderDurabilityBootstrapConfiguration.cs",
    "human-jwt-source-read-fixture-config": f"{TEST_ROOT}/FolderDurabilitySourceReadConfiguration.cs",
    "memories-store-wiring": MEMORIES_COMPOSITION,
    "platform-workload-provider-build": f"{KEYCLOAK}/pom.xml",
    "platform-workload-launcher": LAUNCHER,
    "platform-dapr-composition": f"{PLATFORM}/DaprSelfHostedMtls.cs",
    "platform-dapr-subscriber": f"{PLATFORM}/DaprSelfHostedMtlsSubscriber.cs",
    "builds-package-catalog": f"{BUILDS}/Props/Directory.Packages.props",
    "folders-build-props": "Directory.Build.props",
    "folders-package-props": "Directory.Packages.props",
    "dotnet-sdk-selection": "global.json",
}


class Blocked(Exception):
    """A fixed, safe diagnostic category, never constructed from child text."""


class Cancelled(KeyboardInterrupt):
    pass


@dataclass(frozen=True)
class Scenario:
    id: str
    method_suffix: str
    milestones: tuple[str, ...]
    requires_restart: bool = False

    @property
    def method(self) -> str:
        return f"{TEST_CLASS}.{self.method_suffix}"


COMMON = ("tenant-authority", "organization-command", "organization-grants", "accepted-mutation", "foreign-tenant-denial")
SCENARIOS = (
    Scenario("durability-restart-replay", "AuthenticatedRepositoryShouldPersistAcrossRestartAndReplay",
             (*COMMON, "organization-authority", "idempotency", "host-restart", "zero-checkpoint-replay"), True),
    Scenario("fail-closed", "AuthenticatedRepositoryShouldFailSafelyWithoutAuthorityOrDependencies",
             (*COMMON, "missing-grant-denial", "dependency-failures", "authority-denial")),
)
MILESTONES = {
    "tenant-authority": r"fresh managed tenant, real JWT claims and persisted tenant-access row",
    "organization-command": r"authenticated baseline completed through EventStore",
    "organization-grants": r"three single-operation grants completed and persisted through sequence 5",
    "accepted-mutation": r"persisted folder/event/ACL; events=(?P<events>[1-9][0-9]{0,6}); retainedSha256=(?P<hash>[a-fA-F0-9]{64})",
    "foreign-tenant-denial": r"canonical safe failure and unchanged persisted folder/events",
    "organization-authority": r"managed tenant, explicit baseline/grants, persisted permission row; retainedSha256=(?P<hash>[a-fA-F0-9]{64})",
    "idempotency": r"equivalent replay and conflicting intent preserve retained bytes",
    "host-restart": r"persisted organization/folder authority, actor reconstruction and original retained hashes",
    "zero-checkpoint-replay": r"both folds agree; unknown/version-invalid events fail before persisted advancement",
    "missing-grant-denial": r"canonical safe failure, no retained folder stream or permission row",
    "dependency-failures": r"malformed evidence and bounded unavailable-store failure preserve persisted folder/events",
    "authority-denial": r"missing/revoked/foreign tenant denied without disclosure or folder append",
}
RESTART = re.compile(rf"PASS process-replacement: resource=([a-z-]+); before=({PID}); after=({PID})")


def require(condition, category: str) -> None:
    if not condition:
        raise Blocked(category)


def fixed_version(value: object, category: str) -> str:
    require(isinstance(value, str) and re.fullmatch(VERSION, value) is not None, category)
    return value


def sha256(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def small_bytes(path: Path, limit: int = SMALL_OUTPUT) -> bytes:
    with path.open("rb") as stream:
        data = stream.read(limit + 1)
    require(len(data) <= limit, "private-input-too-large")
    return data


@dataclass(frozen=True)
class Result:
    exit_code: int | None
    failure: str | None
    output: Path | None

    def read(self, limit: int = SMALL_OUTPUT) -> bytes:
        return small_bytes(self.output, limit) if self.output is not None else b""

    def nul_records(self):
        if self.output is None:
            return
        with self.output.open("rb") as stream:
            tail = b""
            while chunk := stream.read(65536):
                *records, tail = (tail + chunk).split(b"\0")
                require(len(tail) <= SMALL_OUTPUT, "git-record-too-large")
                yield from records
            require(not tail, "git-record-malformed")

    def check(self, category: str) -> Result:
        require(self.failure is None, self.failure or category)
        require(self.exit_code == 0, category)
        return self


class Commands:
    """Only typed metadata goes in the receipt. Child output lives in the private job directory."""

    def __init__(self, scratch: Path, source: Path | None = None):
        self.scratch = scratch
        self.source = source
        self.log_dir = scratch / "commands"
        self.log_dir.mkdir(mode=0o700)
        self.index = 0
        self.env = {name: os.environ[name] for name in (
            "PATH", "HOME", "DOTNET_ROOT", "JAVA_HOME", "SSL_CERT_FILE", "SSL_CERT_DIR",
            "HTTP_PROXY", "HTTPS_PROXY", "NO_PROXY", "http_proxy", "https_proxy", "no_proxy",
        ) if name in os.environ}
        local_bypass = ",localhost,127.0.0.1,::1"
        for name in ("NO_PROXY", "no_proxy"):
            self.env[name] = self.env.get(name, "") + local_bypass
        self.env.update({
            "APPDATA": str(scratch / "appdata"), "TMPDIR": str(scratch), "TMP": str(scratch), "TEMP": str(scratch),
            "LANG": "C", "LC_ALL": "C", "DOTNET_CLI_TELEMETRY_OPTOUT": "1", "DOTNET_NOLOGO": "1",
            "GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_NOSYSTEM": "1", "GIT_OPTIONAL_LOCKS": "0",
            "GIT_NO_REPLACE_OBJECTS": "1", "GIT_TERMINAL_PROMPT": "0", "MSBUILDDISABLENODEREUSE": "1",
        })
        if self.env.get("JAVA_HOME"):
            self.env["PATH"] = str(Path(self.env["JAVA_HOME"]) / "bin") + os.pathsep + self.env.get("PATH", os.defpath)

    def run(self, args, cwd: Path, ledger: list, *, public=None, timeout=60, owned=False, env=None) -> Result:
        self.index += 1
        record = {"argv": list(args if public is None else public), "exitCode": None, "status": "not-run"}
        for root, label in ((self.scratch / "checkout", "$CHECKOUT"), (self.source, "$SOURCE")):
            if root is not None and cwd.is_relative_to(root):
                relative = cwd.relative_to(root).as_posix()
                record["cwd"] = label if relative == "." else f"{label}/{relative}"
                break
        ledger.append(record)
        path = self.log_dir / f"{self.index}.log"
        with path.open("xb") as log:
            child = None
            failure = None
            interrupted = False
            try:
                # Defer terminal signals across allocation so a live launcher is always owned
                # before its cancellation can trigger fixture-container cleanup.
                pending = []
                handlers = {number: signal.signal(number, lambda signum, frame: pending.append((signum, frame)))
                            for number in (signal.SIGINT, signal.SIGTERM)} if owned else {}
                try:
                    child = subprocess.Popen(args, cwd=cwd, env=self.env if env is None else env,
                                             stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT,
                                             start_new_session=True)
                finally:
                    for number, handler in handlers.items():
                        signal.signal(number, handler)
                if pending:
                    number, frame = pending[0]
                    if callable(handlers[number]):
                        handlers[number](number, frame)
                    raise Cancelled
                child.wait(timeout=timeout)
            except OSError:
                if child is not None:
                    raise
                record["status"] = "command-unavailable"
                return Result(None, "command-unavailable", None)
            except subprocess.TimeoutExpired:
                failure = "command-timeout"
            except KeyboardInterrupt:
                failure = "cancelled"
                if child is None:
                    raise
            if failure is not None:
                while True:
                    try:
                        interrupted = (self.stop(child, owned) is True) or interrupted
                        break
                    except KeyboardInterrupt:
                        interrupted = True
            record.update(exitCode=child.returncode, status=failure or ("passed" if child.returncode == 0 else "failed"))
            if failure == "cancelled" or interrupted:
                raise Cancelled
            return Result(child.returncode, failure, path)

    @staticmethod
    def stop(child: subprocess.Popen, owned: bool) -> bool:
        # The Platform script owns children in other sessions and releases its lease on SIGTERM.
        interrupted = False
        try:
            if owned:
                child.terminate()
            else:
                os.killpg(child.pid, signal.SIGTERM)
        except ProcessLookupError:
            pass
        deadline = time.monotonic() + (90 if owned else 10)
        while True:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                try:
                    os.killpg(child.pid, signal.SIGKILL)
                except ProcessLookupError:
                    pass
                while True:
                    try:
                        child.wait()
                        return interrupted
                    except KeyboardInterrupt:
                        interrupted = True
            try:
                child.wait(timeout=remaining)
                return interrupted
            except subprocess.TimeoutExpired:
                deadline = 0
            except KeyboardInterrupt:
                interrupted = True


def fixture_docker_shim(real_docker: str, label: str, redis: str, forgejo: str) -> str:
    # This shim executes only inside the private scenario PATH. The Platform launcher and DCP
    # use the same Docker client, but their unrelated arguments pass through unchanged.
    return f'''#!/usr/bin/env python3
import fcntl, os, re, sys
from pathlib import Path

args = sys.argv[1:]
if args[:1] == ["run"] and "--name" in args:
    i = args.index("--name") + 1
    if i < len(args) and re.fullmatch({FIXTURE_NAME_PATTERN!r}, args[i]):
        redis = args[i].startswith("folders-durability-")
        expected = ({redis!r}, "redis-server", "--appendonly", "yes") if redis else ({forgejo!r},)
        port = "127.0.0.1::6379" if redis else "127.0.0.1::3000"
        if i != 4 or args[:4] != ["run", "--detach", "--rm", "--name"] or args[5:7] != ["--publish", port] or tuple(args[-len(expected):]) != expected or any(arg.startswith(("--label", "-l")) for arg in args[1:]):
            sys.exit("Unrecognized disposable fixture container invocation.")
        directory = Path(__file__).parent
        gate = (directory / "gate").open("rb")
        fcntl.flock(gate, fcntl.LOCK_SH)
        if (directory / "sealed").exists():
            sys.exit("Disposable fixture container lease has ended.")
        os.set_inheritable(gate.fileno(), True)
        args[1:1] = ["--label", {label!r}]
os.execv({real_docker!r}, [{real_docker!r}, *args])
'''


class FixtureContainers:
    def __init__(self, commands: Commands, repo: Path, scenario: Scenario, images: dict):
        docker = shutil.which("docker", path=commands.env.get("PATH"))
        require(docker is not None, "fixture-docker-client-unavailable")
        self.docker = str(Path(docker).resolve())
        self.commands, self.repo = commands, repo
        self.token = secrets.token_hex(32)
        self.label = f"{FIXTURE_LABEL}={self.token}"
        self.shim = commands.scratch / f"{scenario.id}-docker"
        self.shim.mkdir(mode=0o700)
        (self.shim / "gate").touch()
        path = self.shim / "docker"
        path.write_text(fixture_docker_shim(self.docker, self.label, images["privateBrokerAndStore"], images["fixtureForgejo"]))
        path.chmod(0o700)
        self.environment = dict(commands.env, PATH=str(self.shim) + os.pathsep + commands.env.get("PATH", os.defpath))

    def ids(self, ledger: list) -> list[str]:
        args = ["container", "ls", "--all", "--no-trunc", "--filter", f"label={self.label}", "--format", "{{.ID}}"]
        result = self.commands.run([self.docker, *args], self.repo, ledger,
                                   public=["docker", *args[:5], "label=$FIXTURE_SCENARIO_LABEL", *args[6:]])
        ids = result.check("fixture-cleanup-list-failed").read().decode("ascii").splitlines()
        require(len(ids) <= 2 and len(ids) == len(set(ids)) and all(CONTAINER_ID.fullmatch(identity) for identity in ids),
                "fixture-cleanup-list-invalid")
        return ids

    def cleanup(self, ledger: list) -> dict:
        import fcntl

        # Refuse future starts, even if a fixture process outlived launcher cancellation.
        (self.shim / "sealed").touch()
        with (self.shim / "gate").open("rb") as gate:
            deadline = time.monotonic() + 10
            while True:
                try:
                    fcntl.flock(gate, fcntl.LOCK_EX | fcntl.LOCK_NB)
                    break
                except BlockingIOError:
                    require(time.monotonic() < deadline, "fixture-container-invocation-still-active")
                    time.sleep(0.1)
            return self.cleanup_sealed(ledger)

    def cleanup_sealed(self, ledger: list) -> dict:
        ids = self.ids(ledger)
        removed = set()
        for attempt in range(2):
            done, failed_remove = self.remove_verified(ids, ledger)
            removed.update(done)
            # Recheck after daemon auto-removal or a late detached launch has had a chance to settle.
            time.sleep(0.25)
            ids = self.ids(ledger)
            if not ids:
                return {"verified": True, "runnerRemovedCount": len(removed), "remainingCount": 0}
            if failed_remove and attempt == 1 and (failed_remove & set(ids)):
                raise Blocked("fixture-cleanup-remove-failed")
        raise Blocked("fixture-cleanup-remains")

    def remove_verified(self, ids: list[str], ledger: list) -> tuple[set[str], set[str]]:
        verified = []
        names = set()
        template = '{{json .Id}} {{json .Name}} {{json (index .Config.Labels "' + FIXTURE_LABEL + '")}}'
        # Verify the full ownership tuple for every candidate before removing any of them.
        for identity in ids:
            args = ["container", "inspect", "--format", template, identity]
            result = self.commands.run([self.docker, *args], self.repo, ledger,
                                       public=["docker", *args[:-1], "$OWNED_CONTAINER_ID"])
            if result.failure is not None:
                raise Blocked(result.failure)
            if result.exit_code != 0:
                require(identity not in self.ids(ledger), "fixture-cleanup-inspect-failed")
                continue
            fields = result.read().decode("ascii").split()
            require(len(fields) == 3, "fixture-cleanup-ownership-unverified")
            observed, name, token = map(json.loads, fields)
            require(observed == identity and token == self.token and isinstance(name, str)
                    and re.fullmatch("/" + FIXTURE_NAME_PATTERN, name), "fixture-cleanup-ownership-unverified")
            verified.append(identity)
            names.add(name)
        if len(verified) == 2:
            require(len(names) == 2 and len({name.rsplit("-", 1)[-1] for name in names}) == 1,
                    "fixture-cleanup-ownership-unverified")
        removed = set()
        failed_remove = set()
        for identity in verified:
            args = ["container", "rm", "--force", "--volumes", identity]
            result = self.commands.run([self.docker, *args], self.repo, ledger,
                                       public=["docker", *args[:-1], "$OWNED_CONTAINER_ID"])
            if result.failure is not None:
                raise Blocked(result.failure)
            if result.exit_code == 0:
                removed.add(identity)
            else:
                failed_remove.add(identity)
        return removed, failed_remove


def git_result(commands: Commands, cwd: Path, ledger: list, *args: str, public=None) -> Result:
    return commands.run(["git", "-c", "core.hooksPath=/dev/null", *args], cwd, ledger,
                        public=public).check("git-inspection-failed")


def git(commands: Commands, cwd: Path, ledger: list, *args: str, public=None) -> bytes:
    return git_result(commands, cwd, ledger, *args, public=public).read()


def gitlinks(commands: Commands, repo: Path, ledger: list, revision: str) -> dict[str, str]:
    entries = git_result(commands, repo, ledger, "ls-tree", "-rz", "--full-tree", revision)
    pins = {}
    for entry in entries.nul_records():
        if entry.startswith(b"160000 commit "):
            raw_sha, _, raw_path = entry[len(b"160000 commit "):].partition(b"\t")
            revision, path = raw_sha.decode("ascii"), os.fsdecode(raw_path)
            require(HEX40.fullmatch(revision), "gitlink-invalid")
            pins[path] = revision
    return pins


def repository_head(commands: Commands, path: Path, ledger: list) -> str:
    require(path.is_dir() and not path.is_symlink() and (path / ".git").exists(), "checkout-unavailable")
    top = os.fsdecode(git(commands, path, ledger, "rev-parse", "--show-toplevel").rstrip(b"\n"))
    require(Path(top).resolve() == path, "checkout-unavailable")
    rev = git(commands, path, ledger, "rev-parse", "--verify", "HEAD^{commit}").strip().decode("ascii")
    require(HEX40.fullmatch(rev), "revision-invalid")
    return rev


def clean(commands: Commands, repo: Path, ledger: list, revision: str, category: str) -> None:
    # Inspect root and each owner independently; compare gitlinks explicitly even if Git ignores them.
    status = git_result(commands, repo, ledger, "status", "--porcelain=v1", "-z", "--untracked-files=all", "--ignore-submodules=all")
    require(not next(status.nul_records(), None), category)
    staged = git_result(commands, repo, ledger, "diff", "--cached", "--name-only", "--no-ext-diff", "-z", revision)
    require(not next(staged.nul_records(), None), category)
    # Git status alone trusts assume-unchanged and skip-worktree bits.
    flags = git_result(commands, repo, ledger, "ls-files", "-v", "-z")
    require(not any(item[:1] == b"S" or item[:1].islower() for item in flags.nul_records()), category)


def source_pins(commands: Commands, repo: Path, ledger: list, receipt: dict) -> dict[str, str]:
    revision = repository_head(commands, repo, ledger)
    receipt["root"] = {"expectedRevision": revision, "observedRevision": revision, "snapshotRevision": None}
    pins = gitlinks(commands, repo, ledger, revision)
    declared = git(commands, repo, ledger, "config", "--blob", f"{revision}:.gitmodules", "--null", "--get-regexp", r"^submodule\..*\.path$")
    paths = [os.fsdecode(entry.partition(b"\n")[2]) for entry in declared.split(b"\0") if entry]
    require(len(set(paths)) == len(paths) and all(OWNER_PATH.fullmatch(path) for path in paths)
            and set(paths) == set(pins) and REQUIRED_OWNERS <= set(pins), "root-owner-declarations-invalid")
    receipt["owners"] = {path: {"expectedRevision": pins[path], "observedRevision": None,
                                 "snapshotRevision": None, "status": "not-run"} for path in sorted(pins)}
    clean(commands, repo, ledger, revision, "root-worktree-dirty")
    require(not (repo / "references").is_symlink(), "owner-checkout-unavailable")
    errors = []
    for path, observation in receipt["owners"].items():
        owner = repo / path
        try:
            observed = repository_head(commands, owner, ledger)
            observation["observedRevision"] = observed
            require(observed == pins[path], "owner-pin-mismatch")
            clean(commands, owner, ledger, observed, "owner-worktree-dirty")
            require(not any((owner / nested / ".git").exists() for nested in gitlinks(commands, owner, ledger, observed)),
                    "nested-owner-initialized")
        except Blocked as error:
            category = "owner-checkout-unavailable" if str(error) == "checkout-unavailable" else str(error)
            observation["status"] = category
            errors.append(category)
        else:
            observation["status"] = "matched"
    require(not errors, errors[0] if errors else "owner-inspection-failed")
    return pins


def disposable_checkout(commands: Commands, source: Path, repo: Path, pins: dict, ledger: list, receipt: dict) -> None:
    for path, metadata in [("", receipt["root"]), *((path, receipt["owners"][path]) for path in sorted(pins))]:
        expected = metadata["expectedRevision"]
        label = f"/{path}" if path else ""
        git(commands, source, ledger, "clone", "--shared", "--no-checkout", "--", str(source / path), str(repo / path),
            public=["git", "clone", "--shared", "--no-checkout", "--", "$SOURCE" + label, "$CHECKOUT" + label])
        git(commands, repo / path, ledger, "checkout", "--detach", "--no-recurse-submodules", expected)
        observed = repository_head(commands, repo / path, ledger)
        metadata["snapshotRevision"] = observed
        require(observed == expected, "disposable-checkout-pin-mismatch")
        if not path:
            require(gitlinks(commands, repo, ledger, observed) == pins, "disposable-checkout-gitlinks-mismatch")
        else:
            require(observed == pins[path], "disposable-checkout-pin-mismatch")
        clean(commands, repo / path, ledger, observed, "disposable-checkout-dirty")


def xml_property(path: Path, name: str) -> str:
    values = [node.text for node in ET.parse(path).findall(f"./PropertyGroup/{name}")]
    require(len(values) == 1, "composition-metadata-invalid")
    return fixed_version(values[0], "composition-metadata-invalid")


def image_declarations(repo: Path, control_plane: str) -> dict:
    launcher = ast.parse(small_bytes(repo / LAUNCHER))
    keycloak = [ast.literal_eval(node.value) for node in launcher.body if isinstance(node, ast.Assign)
                and any(isinstance(target, ast.Name) and target.id == "IMAGE" for target in node.targets)]
    require(len(keycloak) == 1 and isinstance(keycloak[0], str)
            and re.fullmatch(rf"quay\.io/keycloak/keycloak:{VERSION}", keycloak[0]), "keycloak-composition-unrecognized")
    fixture = small_bytes(repo / COMPOSITION["durability-fixture"]).decode("utf-8")
    provider = small_bytes(repo / FORGEJO_FIXTURE).decode("utf-8")
    require('_redisName = "folders-durability-" + _runId;' in fixture
            and '_container = "folders-provider-" + runId;' in provider
            and 'RunAsync("docker", "run", "--detach", "--rm", "--name", _redisName,' in fixture
            and 'RunAsync("docker", "run", "--detach", "--rm", "--name", _container,' in provider,
            "fixture-docker-invocations-unrecognized")
    redis = re.findall(r'"127\.0\.0\.1::6379", "(redis:[0-9]{1,3}(?:\.[0-9]{1,3})?-alpine)", "redis-server"', fixture)
    forgejo = re.findall(rf'"(codeberg\.org/forgejo/forgejo:{VERSION})"', provider)
    memories = small_bytes(repo / MEMORIES_COMPOSITION).decode("utf-8")
    graphs = re.findall(r'\.AddContainer\("memories-graphs", "(falkordb/falkordb)"\)\s*\.WithImageSHA256\("([a-f0-9]{64})"\)', memories)
    vectors = re.findall(r'\.AddContainer\("memories-vectors", "(redis/redis-stack)"\)', memories)
    require(len(redis) == len(forgejo) == len(graphs) == len(vectors) == 1, "fixture-image-composition-unrecognized")
    return {
        "platformWorkloadKeycloak": keycloak[0], "appHostHumanJwtKeycloak": None,
        "fixtureForgejo": forgejo[0], "privateBrokerAndStore": redis[0],
        "appHostMemoriesGraphStore": f"{graphs[0][0]}@sha256:{graphs[0][1]}",
        "appHostMemoriesVectorStore": vectors[0],  # No explicit tag in the owning source.
        "sentry": f"daprio/sentry:{control_plane}", "placement": f"daprio/dapr:{control_plane}",
        "scheduler": f"daprio/dapr:{control_plane}",
    }


def composition(repo: Path, receipt: dict) -> tuple[str, dict]:
    sdk = json.loads(small_bytes(repo / "global.json"))["sdk"]
    sdk_pin = fixed_version(sdk["version"], "composition-metadata-invalid")
    require(sdk.get("rollForward") in ("latestPatch", "disable") and sdk.get("allowPrerelease") is False,
            "dotnet-sdk-policy-unrecognized")
    apphost = ET.parse(repo / COMPOSITION["apphost-project"]).getroot().get("Sdk", "")
    match = re.fullmatch(rf"Aspire\.AppHost\.Sdk/({VERSION})", apphost)
    require(match, "composition-metadata-invalid")
    target = ET.parse(repo / "Directory.Build.props").findtext("./PropertyGroup/TargetFramework")
    require(target and re.fullmatch(r"net[0-9]{1,3}\.[0-9]{1,3}", target), "composition-metadata-invalid")
    catalog = repo / COMPOSITION["builds-package-catalog"]
    eventstore = xml_property(catalog, "HexalithEventStoreVersion")
    control_plane = xml_property(catalog, "HexalithDaprRuntimeVersion")
    cli = xml_property(catalog, "HexalithDaprCliVersion")
    keycloak = [node.get("Version", "") for node in ET.parse(catalog).findall("./ItemGroup/PackageVersion")
                if node.get("Include") == "Aspire.Hosting.Keycloak"]
    require(len(keycloak) == 1 and re.fullmatch(rf"{VERSION}(?:-[a-zA-Z0-9.-]{{1,40}})?", keycloak[0]),
            "keycloak-package-declaration-unrecognized")
    hashes = {name: sha256(repo / path) for name, path in sorted(COMPOSITION.items())}
    receipt["plannedComposition"] = {
        "buildMode": "Debug/source", "targetFramework": target, "eventStoreCatalogVersion": eventstore,
        "dotnetSdk": {"declaredVersion": sdk_pin, "rollForward": sdk["rollForward"]},
        "aspireAppHostSdkVersion": match[1], "daprCliCatalogVersion": cli, "daprControlPlaneCatalogTag": control_plane,
        "inputSha256": hashes, "fingerprintSha256": hashlib.sha256(json.dumps(hashes, sort_keys=True).encode("ascii")).hexdigest(),
        "imageReferences": image_declarations(repo, control_plane),
        "humanJwtKeycloakImageDefaultOwner": {"package": "Aspire.Hosting.Keycloak", "catalogVersion": keycloak[0]},
    }
    return eventstore, receipt["plannedComposition"]


def version_command(commands: Commands, repo: Path, ledger: list, argv: list[str], pattern: str,
                    category: str, *, public=None) -> str:
    result = commands.run(argv, repo, ledger, public=public).check(category)
    matches = re.findall(pattern, result.read().decode("utf-8", errors="replace"), re.MULTILINE)
    require(len(matches) == 1, category)
    return matches[0]


def dotnet_sdk(commands: Commands, repo: Path, ledger: list, planned: dict, tools: dict) -> None:
    observed = version_command(commands, repo, ledger, ["dotnet", "--version"], rf"^({VERSION})\s*$", "dotnet-sdk-unavailable")
    tools["dotnetSdk"] = observed
    required = planned["dotnetSdk"]["declaredVersion"]
    actual = tuple(map(int, observed.split(".")))
    pin = tuple(map(int, required.split(".")))
    patch_matches = actual[:2] == pin[:2] and actual[2] // 100 == pin[2] // 100 and actual[2] >= pin[2]
    require(actual == pin or (planned["dotnetSdk"]["rollForward"] == "latestPatch" and patch_matches), "dotnet-sdk-mismatch")


def validated_bundle(path: Path | None) -> Path:
    require(path is not None, "explicit-aspire-bundle-required")
    bundle = path.resolve()
    dcp, dashboard = bundle / "dcp/dcp", bundle / "dashboard/Aspire.Dashboard"
    require(not any(char in str(bundle) for char in '\r\n;,\"\'%') and not str(bundle).endswith(" ")
            and dcp.is_file() and os.access(dcp, os.X_OK)
            and ((dashboard.is_file() and os.access(dashboard, os.X_OK)) or (dashboard.parent / "Aspire.Dashboard.dll").is_file()),
            "explicit-aspire-bundle-invalid")
    return bundle


def local_runtime(commands: Commands, repo: Path, ledger: list, planned: dict, tools: dict, bundle_selector: Path | None) -> Path:
    bundle = validated_bundle(bundle_selector)
    tools["aspireCli"] = version_command(commands, repo, ledger, ["aspire", "--version"],
        rf"^({VERSION}(?:\+[a-f0-9]{{7,64}})?)\s*$", "aspire-cli-unavailable")
    dapr = commands.run(["dapr", "--version"], repo, ledger).check("dapr-cli-unavailable").read().decode("utf-8", errors="replace")
    for key, label in (("daprCli", "CLI"), ("daprCliReportedRuntime", "Runtime")):
        match = re.findall(rf"^{label} version: ({VERSION})[ \t\r]*$", dapr, re.MULTILINE)
        require(len(match) == 1, "dapr-cli-version-unrecognized")
        tools[key] = match[0]
    require(tools["daprCli"] == planned["daprCliCatalogVersion"], "dapr-cli-catalog-mismatch")
    # Platform resolves the native binary from this home independently of the Dapr CLI.
    runtime = Path.home() / ".dapr/bin/daprd"
    tools["daprdBinary"] = {
        "version": version_command(commands, repo, ledger, [str(runtime), "--version"],
                                   rf"^({VERSION})\s*$", "native-daprd-unavailable", public=["$DAPRD", "--version"]),
        "sha256": sha256(runtime),
    }
    require(tools["daprdBinary"]["version"] == tools["daprCliReportedRuntime"], "native-daprd-selection-mismatch")
    require(tools["daprdBinary"]["version"] == planned["daprControlPlaneCatalogTag"], "native-daprd-catalog-mismatch")
    tools["openssl"] = version_command(commands, repo, ledger, ["openssl", "version"],
        rf"^OpenSSL ({VERSION})(?: |$)", "openssl-unavailable")
    tools["java"] = version_command(commands, repo, ledger, ["java", "-version"],
        r'^(?:openjdk|java) version "([0-9]{1,3}(?:\.[0-9]{1,5}){0,3})"', "java-unavailable")
    tools["javac"] = version_command(commands, repo, ledger, ["javac", "-version"],
        r"^javac ([0-9]{1,3}(?:\.[0-9]{1,5}){0,3})\s*$", "javac-unavailable")
    require(min(int(tools[name].split(".")[0]) for name in ("java", "javac")) >= 21, "java-version-incompatible")
    tools["maven"] = version_command(commands, repo, ledger, ["mvn", "-B", "-ntp", "-version"],
        rf"Apache Maven ({VERSION})(?:[^0-9.]|$)", "maven-unavailable")
    endpoint = commands.run(["docker", "context", "inspect", "--format", "{{.Endpoints.docker.Host}}"], repo, ledger).check(
        "docker-context-unavailable").read().decode("utf-8").strip()
    require(re.fullmatch(r"unix:///[A-Za-z0-9/._-]+", endpoint), "docker-context-not-local")
    try:
        is_socket = stat.S_ISSOCK(Path(endpoint.removeprefix("unix://")).stat().st_mode)
    except OSError:
        is_socket = False
    require(is_socket, "docker-context-unavailable")
    # Pin all later Docker clients (including the Platform launcher and its child) to the checked local socket.
    commands.env["DOCKER_HOST"] = endpoint
    tools["dockerServer"] = version_command(commands, repo, ledger, ["docker", "info", "--format", "{{.ServerVersion}}"],
        rf"^({VERSION})(?:\s*|[-+][A-Za-z0-9.-]{{1,32}}\s*)$", "docker-daemon-unavailable")
    commands.run(["dotnet", "dev-certs", "https", "--check"], repo, ledger).check("development-certificate-unavailable")
    return bundle


def apphost_dcp(repo: Path, tfm: str) -> Path:
    # Read the path actually embedded by the fresh build, not a similarly named tool on PATH.
    generated = repo / APPHOST / "obj/Debug" / tfm / "Hexalith.Folders.AppHost.AssemblyInfo.cs"
    code = small_bytes(generated).decode("utf-8")
    quoted = r'"(?:[^"\\]|\\["\\])*"'
    attribute = re.compile(rf'AssemblyMetadata\("dcpclipath",\s*\(?\s*((?:{quoted}\s*\+\s*)*{quoted})\s*\)?\)')
    paths = attribute.findall(code)
    require(len(paths) == 1, "sdk-selected-dcp-unobserved")
    selected = Path("".join(json.loads(part) for part in re.findall(quoted, paths[0])))
    require(selected.is_absolute() and selected.name == "dcp" and selected.is_file(), "sdk-selected-dcp-unavailable")
    return selected


def host_artifact(resource: str, tfm: str) -> str:
    project = HOSTS[resource]
    return f"src/{project}/bin/Debug/{tfm}/{project}.dll"


def record_keycloak_default(repo: Path, planned: dict) -> None:
    # Keycloak's Human JWT image is chosen by the pinned integration package, not the Platform launcher.
    assets = json.loads(small_bytes(repo / APPHOST / "obj/project.assets.json", TEST_OUTPUT))
    version = planned["humanJwtKeycloakImageDefaultOwner"]["catalogVersion"]
    library = assets.get("libraries", {}).get(f"Aspire.Hosting.Keycloak/{version}", {})
    package = f"aspire.hosting.keycloak/{version.lower()}"
    if library.get("path") != package:
        return
    docs = [path for path in library.get("files", []) if re.fullmatch(r"lib/net[0-9]{1,3}\.[0-9]{1,3}/Aspire\.Hosting\.Keycloak\.xml", path)]
    for folder in assets.get("packageFolders", {}):
        if len(docs) != 1:
            return
        path = Path(folder) / package / docs[0]
        if path.is_file():
            members = ET.parse(path).findall("./members/member")
            values = {member.get("name"): member.findtext("remarks") for member in members}
            prefix = "F:Aspire.Hosting.Keycloak.KeycloakContainerImageTags."
            registry, image, tag = (values.get(prefix + name, "") or "" for name in ("Registry", "Image", "Tag"))
            if registry == "quay.io" and image == "keycloak/keycloak" and re.fullmatch(r"[0-9]{1,3}\.[0-9]{1,3}(?:\.[0-9]{1,3})?", tag):
                planned["imageReferences"]["appHostHumanJwtKeycloak"] = f"{registry}/{image}:{tag}"
            return


def fresh_artifacts(commands: Commands, repo: Path, ledger: list, planned: dict, tools: dict, artifacts: dict, bundle: Path) -> str:
    tfm = planned["targetFramework"]
    dcp = apphost_dcp(repo, tfm)
    require(dcp.resolve() == (bundle / "dcp/dcp").resolve(), "sdk-selected-dcp-bundle-mismatch")
    result = commands.run([str(dcp), "version"], repo, ledger, public=["$SDK_SELECTED_DCP", "version"]).check("sdk-selected-dcp-unavailable")
    version = json.loads(result.read())
    require(isinstance(version, dict) and isinstance(version.get("commitHash"), str) and HEX40.fullmatch(version["commitHash"]),
            "sdk-selected-dcp-version-unrecognized")
    tools["sdkSelectedDcp"] = {"version": fixed_version(version.get("version"), "sdk-selected-dcp-version-unrecognized"),
                               "commit": version["commitHash"], "sha256": sha256(dcp)}
    assembly = f"{TEST_ROOT}/bin/Debug/{tfm}/{ASSEMBLY}.dll"
    paths = {"xunitAssembly": assembly, "appHost": f"{APPHOST}/bin/Debug/{tfm}/Hexalith.Folders.AppHost.dll",
             "tenants": f"{TENANTS}/src/Hexalith.Tenants/bin/Debug/{tfm}/Hexalith.Tenants.dll",
             "memories": f"{Path(MEMORIES_SERVER).parent}/bin/Debug/{tfm}/Hexalith.Memories.Server.dll",
             "keycloakProvider": PROVIDER, **{host: host_artifact(host, tfm) for host in HOSTS}}
    for label, path in paths.items():
        candidate = repo / path
        require(candidate.is_file() and not candidate.is_symlink() and candidate.resolve().is_relative_to(repo)
                and candidate.stat().st_size > 0, "fresh-build-artifact-missing")
        artifacts[label] = sha256(candidate)
    record_keycloak_default(repo, planned)
    return assembly


def xunit_observation(path: Path, scenario: Scenario) -> tuple[dict, str | None, str]:
    if not path.is_file() or path.is_symlink():
        return {}, "xunit-report-missing", ""
    try:
        raw = small_bytes(path, TEST_OUTPUT)
        # xUnit does not use a DTD. Do not process attacker-controlled entity expansion.
        require(b"<!DOCTYPE" not in raw and b"\x00" not in raw, "xunit-report-malformed")
        root = ET.fromstring(raw)
    except (OSError, Blocked, ET.ParseError):
        return {}, "xunit-report-malformed", ""
    assemblies = root.findall("assembly")
    all_tests = root.findall(".//test")
    if root.tag != "assemblies" or len(assemblies) != 1 or len(root.findall(".//assembly")) != 1:
        return {}, "xunit-report-malformed", ""
    assembly = assemblies[0]
    fields = {name: assembly.get(name, "") for name in COUNTS}
    if not all(COUNT.fullmatch(value) for value in fields.values()):
        return {}, "xunit-report-malformed", ""
    counts = {name: int(value) for name, value in fields.items()}
    data = {"counts": counts, "selected": None, "result": None}
    if counts["total"] == 0 and not all_tests:
        return data, "xunit-zero-tests", ""
    if len(all_tests) != 1 or len(assembly.findall("./collection/test")) != 1:
        return data, "xunit-selection-mismatch", ""
    test = all_tests[0]
    selected = test.get("type") == TEST_CLASS and test.get("method") == scenario.method_suffix
    result = test.get("result")
    data.update(selected=selected, result=result if result in ("Pass", "Fail", "Skip", "NotRun") else None)
    if not selected:
        return data, "xunit-selection-mismatch", ""
    if counts["skipped"] or counts["not-run"] or result in ("Skip", "NotRun"):
        return data, "xunit-skipped-or-not-run", ""
    if counts["failed"] or counts["errors"] or result == "Fail" or assembly.findall(".//error") or test.find("failure") is not None:
        return data, "xunit-test-failed", ""
    if counts != COUNTS or result != "Pass" or len(test.findall("output")) != 1 or list(test.find("output")):
        return data, "xunit-report-malformed", ""
    return data, None, test.findtext("output", default="")


def milestone_observations(output: str, scenario: Scenario) -> tuple[dict, dict, str | None]:
    observations = {}
    replacements = {}
    for line in output.splitlines():
        if line.startswith("PASS process-replacement:"):
            match = RESTART.fullmatch(line)
            if not scenario.requires_restart or not match:
                return observations, replacements, "restart-observation-invalid"
            host, before, after = match[1], int(match[2]), int(match[3])
            if host not in HOSTS or host in replacements or before == after or max(before, after) >= 2**31:
                return observations, replacements, "restart-observation-invalid"
            replacements[host] = {"before": before, "after": after}
            continue
        for label in scenario.milestones:
            prefix = f"PASS {label}: "
            if line.startswith(prefix):
                milestone = re.fullmatch(MILESTONES[label], line[len(prefix):])
                if label in observations or not milestone:
                    return observations, replacements, "assertion-observation-invalid"
                groups = milestone.groupdict()
                values = {"observed": True}
                if "hash" in groups:
                    values["retainedSha256"] = groups["hash"].lower()
                if "events" in groups:
                    values["eventCount"] = int(groups["events"])
                observations[label] = values
                break
    if scenario.requires_restart and replacements.keys() != HOSTS.keys():
        return observations, replacements, "restart-observations-incomplete"
    if observations.keys() != set(scenario.milestones):
        return observations, replacements, "assertion-observations-incomplete"
    return observations, replacements, None


def runtime_observation(output: str, repo: Path, planned: dict, artifacts: dict, replacements: dict) -> tuple[dict, str | None]:
    """Use Platform's lease summary and fixture process bindings without relaying private fields."""
    observed = {"platformWorkloadKeycloak": None, "hostBinaryMatches": {}, "managedProcessReplacements": {}}
    bindings: dict[str, dict[int, set[int]]] = {host: {} for host in HOSTS}
    last_line = next((line for line in reversed(output.splitlines()) if line.strip()), "")
    try:
        summary = json.loads(last_line)
    except (ValueError, RecursionError):
        summary = None
    if isinstance(summary, dict) and summary.get("qualification") == "run-owned enrollment":
        image = summary.get("imageId")
        version = summary.get("serverVersion")
        provider = summary.get("providerSha256")
        if (isinstance(image, str) and IMAGE_ID.fullmatch(image)
                and version == planned["imageReferences"]["platformWorkloadKeycloak"].rsplit(":", 1)[-1]
                and isinstance(provider, str) and HEX64.fullmatch(provider)
                and provider.lower() == artifacts["keycloakProvider"] and summary.get("provisioned") is True
                and type(summary.get("observedRemainingContainers")) is int and summary["observedRemainingContainers"] == 0
                and type(summary.get("observedRemainingTemporaryPaths")) is int and summary["observedRemainingTemporaryPaths"] == 0):
            observed["platformWorkloadKeycloak"] = {"version": version, "imageId": image, "providerSha256": provider.lower(), "leaseCleanupObserved": True}
    for line in output.splitlines():
        if not line.startswith("RUNTIME_BINDING "):
            continue
        try:
            value = json.loads(line.removeprefix("RUNTIME_BINDING "))
        except (ValueError, RecursionError):
            continue
        if not isinstance(value, dict):
            continue
        resource = value.get("resource")
        if not isinstance(resource, str) or resource not in HOSTS:
            continue
        expected = repo / host_artifact(resource, planned["targetFramework"])
        if value.get("path") != str(expected):
            continue
        digest = value.get("sha256")
        identity = value.get("launcherProcessId")
        pid = value.get("processId")
        if (not isinstance(digest, str) or not HEX64.fullmatch(digest) or digest.lower() != artifacts[resource]
                or type(identity) is not int or not 0 < identity < 2**31
                or type(pid) is not int or not 0 < pid < 2**31):
            return observed, "owning-host-binary-mismatch"
        bindings[resource].setdefault(identity, set()).add(pid)
    for host in HOSTS:
        needed = set(replacements.get(host, {}).values())
        if bindings[host] and needed <= bindings[host].keys():
            observed["hostBinaryMatches"][host] = True
        if needed:
            before = bindings[host].get(replacements[host]["before"], set())
            after = bindings[host].get(replacements[host]["after"], set())
            if len(before) != 1 or len(after) != 1 or before == after:
                return observed, "managed-process-replacement-unverified"
            observed["managedProcessReplacements"][host] = {"before": next(iter(before)), "after": next(iter(after))}
    if observed["platformWorkloadKeycloak"] is None:
        return observed, "platform-enrollment-observation-incomplete"
    if observed["hostBinaryMatches"].keys() != HOSTS.keys():
        return observed, "owning-host-binary-observations-incomplete"
    return observed, None


def scenario_receipt(scenario: Scenario) -> dict:
    return {
        "id": scenario.id, "method": scenario.method, "status": "not-run", "diagnostic": None,
        "positiveEvidenceEligible": False, "commands": [], "xunit": None,
        "assertionMilestones": {}, "processReplacements": {}, "restartScope": None, "fixtureContainerCleanup": None,
        "runtimeObservations": {"platformWorkloadKeycloak": None, "hostBinaryMatches": {}, "managedProcessReplacements": {}},
    }


def assess_scenario(scenario: Scenario, result: Result, report: Path, repo: Path, planned: dict, artifacts: dict, receipt: dict) -> None:
    xunit, xml_error, test_output = xunit_observation(report, scenario)
    receipt["xunit"] = xunit or None
    error = result.failure or xml_error or ("scenario-exit-nonzero" if result.exit_code != 0 else None)
    if error is None:
        milestones, replacements, error = milestone_observations(test_output, scenario)
        receipt.update(assertionMilestones=milestones, processReplacements=replacements)
        if error is None:
            runtime, error = runtime_observation(result.read(TEST_OUTPUT).decode("utf-8", errors="replace"), repo,
                                                 planned, artifacts, replacements)
            receipt["runtimeObservations"] = runtime
    if error is not None:
        receipt.update(status="failed", diagnostic=error)
    else:
        receipt.update(status="passed", positiveEvidenceEligible=True)
        if scenario.requires_restart:
            receipt["restartScope"] = {
                "unchangedPersistedStateAsserted": True,
                "notTargetedForRestart": ["private-broker-and-state-store", "apphost-human-jwt-keycloak", "platform-workload-keycloak"],
                "privateRedisProcessUptimeObserved": False,
            }


def new_receipt() -> dict:
    return {
        "schema": "hexalith.folders.dcp-verification/v1", "profile": PROFILE,
        "runnerSha256": None, "status": "blocked", "positiveEvidenceEligible": False, "firstBlockedStage": None,
        "root": None, "owners": {}, "plannedComposition": None,
        "toolObservations": {name: None for name in (
            "python", "dotnetSdk", "aspireCli", "sdkSelectedDcp", "daprCli", "daprCliReportedRuntime", "daprdBinary",
            "dockerServer", "openssl", "java", "javac", "maven",
        )},
        "unobservedRuntimeValues": ["private-broker-store-image-id", "private-redis-process-uptime", "fixture-forgejo-image-id",
                                    "apphost-human-jwt-keycloak-image-id", "apphost-memories-graph-store-image-id",
                                    "apphost-memories-vector-store-image-id", "sentry-image-id", "placement-image-id",
                                    "scheduler-image-id", "effective-rewritten-component-digests"],
        "artifactSha256": {},
        "preparation": [{"id": stage, "status": "not-run", "diagnostic": None, "commands": []} for stage in STAGES],
        "scenarios": [scenario_receipt(scenario) for scenario in SCENARIOS],
    }


def run_lane(source: Path, scratch: Path, receipt: dict, bundle_selector: Path | None = None) -> int:
    current = None
    stages = {stage["id"]: stage for stage in receipt["preparation"]}

    def prepare(name, action):
        nonlocal current
        current = stages[name]
        result = action(current["commands"])
        current["status"] = "passed"
        current = None
        return result

    def fail(category):
        if current is None:
            receipt["firstBlockedStage"] = {"id": "runner", "diagnostic": category}
        else:
            current.update(status="blocked", diagnostic=category)
            receipt["firstBlockedStage"] = {"id": current["id"], "diagnostic": category}
        return 1

    try:
        require(sys.platform == "linux", "linux-required")
        source = source.resolve()
        require(not scratch.is_relative_to(source), "scratch-must-be-outside-source")
        repo = scratch / "checkout"
        commands = Commands(scratch, source)
        tools = receipt["toolObservations"]
        artifacts = receipt["artifactSha256"]
        tools["python"] = ".".join(map(str, sys.version_info[:3]))
        pins = prepare("source-pins", lambda ledger: source_pins(commands, source, ledger, receipt))
        prepare("disposable-checkout", lambda ledger: disposable_checkout(commands, source, repo, pins, ledger, receipt))
        eventstore, planned = prepare("composition-inputs", lambda _: composition(repo, receipt))
        prepare("dotnet-sdk", lambda ledger: dotnet_sdk(commands, repo, ledger, planned, tools))
        source_mode = ["-p:UseHexalithProjectReferences=true", "-p:UseNuGetDeps=false", f"-p:HexalithEventStoreVersion={eventstore}"]
        prepare("frontcomposer-compatibility", lambda ledger: commands.run([
            "dotnet", "msbuild", FRONT_PROJECT, "-target:ValidateFrontComposerEventStoreVersion", "-p:Configuration=Debug",
            *source_mode, "-m:1", "-nr:false",
        ], repo, ledger, timeout=300).check("frontcomposer-eventstore-qualification-failed"))
        bundle = prepare("local-runtime-prerequisites", lambda ledger: local_runtime(commands, repo, ledger, planned, tools, bundle_selector))
        commands.env["AspireCliBundlePath"] = str(bundle)
        asp = "-p:AspireCliBundlePath="
        build_args = ["-c", "Debug", "-m:1", "-nr:false", "-p:UseSharedCompilation=false", *source_mode]

        def build(ledger, project, category, *options):
            cmd = ["dotnet", "build", project, *build_args, *options]
            return commands.run([*cmd, asp + str(bundle)], repo, ledger, public=[*cmd, asp + "$ASPIRE_BUNDLE"],
                                timeout=1800).check(category)

        prepare("folders-source-build", lambda ledger: build(ledger, "Hexalith.Folders.slnx", "folders-source-build-failed",
                                                             "-p:EnablePrivateCatalogInvocationProof=true"))
        prepare("memories-source-build", lambda ledger: build(ledger, f"{MEMORIES_SERVER}.csproj", "memories-source-build-failed"))
        prepare("platform-provider-build", lambda ledger: commands.run([
            "mvn", "-B", "-ntp", "-f", f"{KEYCLOAK}/pom.xml", "package",
        ], repo, ledger, timeout=900).check("platform-provider-build-failed"))
        assembly = prepare("fresh-runtime-artifacts", lambda ledger: fresh_artifacts(commands, repo, ledger, planned, tools, artifacts, bundle))
    except Blocked as error:
        return fail(str(error))
    except (OSError, ValueError, SyntaxError, KeyError, TypeError, ET.ParseError, RecursionError):
        return fail("preparation-input-unavailable-or-invalid")
    except KeyboardInterrupt:
        return fail("cancelled")

    for scenario, observation in zip(SCENARIOS, receipt["scenarios"], strict=True):
        # Private, unique report destinations have no prior results to reuse.
        report = scratch / f"{scenario.id}.xml"
        argv = [sys.executable, "-B", LAUNCHER, "--owner", "disposable-folders-acceptance",
                "--lifetime-seconds", str(LEASE_SECONDS), "--", "dotnet", assembly,
                "-method", scenario.method, "-explicit", "on", "-showLiveOutput", "-noColor", "-xml", str(report)]
        public = ["python3", *argv[1:-1], f"$PRIVATE/{report.name}"]
        observation["environment"] = {"HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION": "true"}
        containers = None
        cancelled = False
        try:
            require(not report.exists() and sha256(repo / assembly) == artifacts["xunitAssembly"], "fresh-test-assembly-binding-lost")
            containers = FixtureContainers(commands, repo, scenario, planned["imageReferences"])
            env = dict(containers.environment, HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION="true")
            result = commands.run(argv, repo, observation["commands"], public=public,
                                  timeout=LEASE_SECONDS + 120, owned=True, env=env)
            assess_scenario(scenario, result, report, repo, planned, artifacts, observation)
        except Blocked as error:
            observation.update(status="failed", diagnostic=str(error))
        except (OSError, ValueError, RecursionError):
            observation.update(status="failed", diagnostic="scenario-evidence-unavailable-or-invalid")
        except KeyboardInterrupt:
            observation.update(status="failed", diagnostic="cancelled")
            cancelled = True
        finally:
            if containers is not None:
                try:
                    try:
                        observation["fixtureContainerCleanup"] = containers.cleanup(observation["commands"])
                    except KeyboardInterrupt:
                        cancelled = True
                        observation["fixtureContainerCleanup"] = containers.cleanup(observation["commands"])
                except (Blocked, OSError, ValueError, RecursionError, KeyboardInterrupt) as error:
                    category = str(error) if isinstance(error, Blocked) else "fixture-cleanup-verification-unavailable"
                    observation["fixtureContainerCleanup"] = {"verified": False, "diagnostic": category}
                    observation.update(status="failed", positiveEvidenceEligible=False)
                    if observation["diagnostic"] is None:
                        observation["diagnostic"] = "fixture-container-cleanup-unverified"
        if cancelled:
            observation.update(status="failed", positiveEvidenceEligible=False)
            if observation["diagnostic"] is None:
                observation["diagnostic"] = "cancelled"
            break

    passed = all(scenario["positiveEvidenceEligible"] for scenario in receipt["scenarios"])
    receipt.update(positiveEvidenceEligible=passed, status="passed" if passed else "failed")
    return 0 if passed else 1


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", required=True, type=Path, help="clean Folders checkout with its exact root owners present")
    parser.add_argument("--profile", choices=[PROFILE], default=PROFILE, help="reviewed live profile (default: %(default)s)")
    parser.add_argument("--aspire-bundle", type=Path, help="already installed Aspire bundle (required before source builds)")
    args = parser.parse_args(argv)
    receipt = new_receipt()

    cancelling = False

    def cancel(*_):
        nonlocal cancelling
        if not cancelling:
            cancelling = True
            raise Cancelled

    original_handlers = {number: signal.signal(number, cancel) for number in (signal.SIGTERM, signal.SIGINT)}
    receipt["startedUtc"] = datetime.now(timezone.utc).isoformat(timespec="seconds")
    try:
        receipt["runnerSha256"] = sha256(Path(__file__).resolve())
        with tempfile.TemporaryDirectory(prefix="folders-dcp-lane-") as directory:
            code = run_lane(args.repo, Path(directory).resolve(), receipt, args.aspire_bundle)
    except (OSError, KeyboardInterrupt) as error:
        receipt.update(status="blocked", positiveEvidenceEligible=False)
        receipt["firstBlockedStage"] = {"id": "runner", "diagnostic": "cancelled" if isinstance(error, KeyboardInterrupt) else "private-workspace-unavailable"}
        code = 1
    finally:
        for number, handler in original_handlers.items():
            signal.signal(number, handler)
    receipt["finishedUtc"] = datetime.now(timezone.utc).isoformat(timespec="seconds")
    print(json.dumps(receipt, indent=2, sort_keys=True))
    return code


if __name__ == "__main__":
    sys.exit(main())
