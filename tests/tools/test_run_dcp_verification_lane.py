"""Synthetic harness regressions. None starts the live lane or writes an evidence receipt."""

from __future__ import annotations

import json
from pathlib import Path
import signal
import subprocess
import tempfile
import unittest
from unittest.mock import Mock, patch
import xml.etree.ElementTree as ET

import run_dcp_verification_lane as lane


SENTINEL = "do-not-retain secret=https://private.example/auth?token=leak /home/user/protected.txt"
DIGEST = "a" * 64
PROVIDER_DIGEST = "b" * 64
MILESTONES = {
    "accepted-mutation": f"persisted folder/event/ACL; events=1; retainedSha256={DIGEST.upper()}",
    "organization-authority": f"managed tenant, explicit baseline/grants, persisted permission row; retainedSha256={DIGEST}",
}


class EvidenceTests(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.repo = Path(workspace.name).resolve()
        self.report = self.repo / "private.xml"
        self.log = self.repo / "private.log"
        self.planned = {"targetFramework": "net11.0", "imageReferences": {"platformWorkloadKeycloak": "quay.io/keycloak/keycloak:1.2.3"}}
        self.hashes = {"keycloakProvider": PROVIDER_DIGEST, **dict.fromkeys(lane.HOSTS, DIGEST)}
        self.scenario = lane.SCENARIOS[0]

    def write_report(self, *, counts=None, result="Pass", method=None, output=None, extra_test=False):
        expected = lane.COUNTS | (counts or {})
        root = ET.Element("assemblies")
        assembly = ET.SubElement(root, "assembly", **{name: str(value) for name, value in expected.items()}, name=SENTINEL)
        collection = ET.SubElement(assembly, "collection")
        if result is not None:
            test = ET.SubElement(collection, "test", result=result, type=lane.TEST_CLASS,
                                 method=method or self.scenario.method_suffix, name=SENTINEL)
            ET.SubElement(test, "output").text = SENTINEL if output is None else output
        if extra_test:
            ET.SubElement(collection, "test", result="Skip", type=SENTINEL, method=SENTINEL)
        ET.ElementTree(root).write(self.report, encoding="utf-8")

    def good_output(self):
        lines = [SENTINEL, *(f"PASS {label}: {MILESTONES.get(label, lane.MILESTONES[label])}"
                             for label in self.scenario.milestones)]
        if self.scenario.requires_restart:
            lines += [f"PASS process-replacement: resource={host}; before={i}; after={i + 10}"
                      for i, host in enumerate(lane.HOSTS, 101)]
        return "\n".join(lines)

    def good_log(self):
        entries = [SENTINEL]
        for i, host in enumerate(lane.HOSTS, 101):
            for identity in (i, i + 10):
                entries.append("RUNTIME_BINDING " + json.dumps({
                    "resource": host, "launcherProcessId": identity, "processId": identity + 100,
                    "path": str(self.repo / lane.host_artifact(host, "net11.0")),
                    "sha256": DIGEST.upper(), "pdbPath": SENTINEL,
                }))
        entries.append(json.dumps({
            "qualification": "run-owned enrollment", "provisioned": True, "imageId": "sha256:" + DIGEST,
            "providerSha256": PROVIDER_DIGEST, "serverVersion": "1.2.3", "observedRemainingContainers": 0,
            "observedRemainingTemporaryPaths": 0, "privateKey": SENTINEL,
        }))
        return "\n".join(entries)

    def assess(self, exit_code=0, failure=None):
        observed = lane.scenario_receipt(self.scenario)
        lane.assess_scenario(self.scenario, lane.Result(exit_code, failure, self.log), self.report,
                             self.repo, self.planned, self.hashes, observed)
        self.assertNotIn("do-not-retain", json.dumps(observed))
        self.assertNotIn("/home/user", json.dumps(observed))
        self.assertNotIn(str(self.repo), json.dumps(observed))
        return observed

    def test_exact_passing_receipt_contains_only_typed_observations(self):
        self.write_report(output=self.good_output())
        self.log.write_text(self.good_log())
        observed = self.assess()
        self.assertTrue(observed["positiveEvidenceEligible"])
        self.assertEqual("passed", observed["status"])
        self.assertEqual(lane.COUNTS, observed["xunit"]["counts"])
        self.assertEqual(DIGEST, observed["assertionMilestones"]["accepted-mutation"]["retainedSha256"])
        self.assertEqual(set(lane.HOSTS), set(observed["processReplacements"]))
        self.assertEqual({"before": 103, "after": 113}, observed["processReplacements"]["folders-workers-replica"])
        self.assertEqual(set(lane.HOSTS), set(observed["runtimeObservations"]["hostBinaryMatches"]))
        self.assertEqual("sha256:" + DIGEST, observed["runtimeObservations"]["platformWorkloadKeycloak"]["imageId"])
        self.assertEqual({"before": 203, "after": 213}, observed["runtimeObservations"]["managedProcessReplacements"]["folders-workers-replica"])
        self.assertTrue(observed["restartScope"]["unchangedPersistedStateAsserted"])
        self.assertFalse(observed["restartScope"]["privateRedisProcessUptimeObserved"])

    def test_denial_scenario_has_its_own_exact_assertions_not_a_restart_claim(self):
        self.scenario = lane.SCENARIOS[1]
        self.write_report(output=self.good_output())
        self.log.write_text(self.good_log())
        observed = self.assess()
        self.assertTrue(observed["positiveEvidenceEligible"])
        self.assertEqual(set(self.scenario.milestones), set(observed["assertionMilestones"]))
        self.assertFalse(observed["processReplacements"])
        self.assertIsNone(observed["restartScope"])

    def test_missing_and_malformed_xml_are_not_evidence(self):
        self.assertEqual("xunit-report-missing", self.assess()["diagnostic"])
        for raw in (b"unfinished xml", b"<!DOCTYPE assemblies [<!ENTITY x 'private'>]><assemblies/>", b"<wrong/>"):
            with self.subTest(raw=raw):
                self.report.write_bytes(raw)
                observed = self.assess()
                self.assertFalse(observed["positiveEvidenceEligible"])
                self.assertEqual("xunit-report-malformed", observed["diagnostic"])

    def test_bad_xunit_selections_fail_closed(self):
        cases = (
            ({"result": "Skip", "counts": {"passed": 0, "skipped": 1}}, "xunit-skipped-or-not-run"),
            ({"result": "NotRun", "counts": {"passed": 0, "not-run": 1}}, "xunit-skipped-or-not-run"),
            ({"result": "Fail", "counts": {"passed": 0, "failed": 1}}, "xunit-test-failed"),
            ({"counts": {"errors": 1}}, "xunit-test-failed"),
            ({"method": SENTINEL}, "xunit-selection-mismatch"),
            ({"extra_test": True}, "xunit-selection-mismatch"),
            ({"result": None, "counts": {"total": 0, "passed": 0}}, "xunit-zero-tests"),
            ({"counts": {"total": SENTINEL}}, "xunit-report-malformed"),
        )
        for args, category in cases:
            with self.subTest(category=category):
                self.write_report(**args)
                observed = self.assess()
                self.assertFalse(observed["positiveEvidenceEligible"])
                self.assertEqual(category, observed["diagnostic"])

    def test_nonzero_child_exit_or_timeout_cannot_be_overridden_by_report(self):
        self.write_report(output=self.good_output())
        self.log.write_text(self.good_log())
        self.assertEqual("scenario-exit-nonzero", self.assess(exit_code=1)["diagnostic"])
        self.assertEqual("command-timeout", self.assess(exit_code=-15, failure="command-timeout")["diagnostic"])

    def test_missing_or_unproven_replacement_cannot_close_durability(self):
        for line, expected in (
            (None, "restart-observations-incomplete"),
            ("PASS process-replacement: resource=eventstore; before=104; after=104", "restart-observation-invalid"),
            (f"PASS process-replacement: resource={SENTINEL}; before=104; after=114", "restart-observation-invalid"),
        ):
            with self.subTest(expected=expected):
                output = self.good_output().splitlines()[:-1]
                self.write_report(output="\n".join(output + ([line] if line else [])))
                observed = self.assess()
                self.assertEqual(expected, observed["diagnostic"])
                self.assertFalse(observed["positiveEvidenceEligible"])
                self.assertIsNone(observed["restartScope"])

    def test_missing_milestone_is_not_covered_by_xml_pass(self):
        self.write_report(output=self.good_output().replace("PASS zero-checkpoint-replay:", "not observed:"))
        self.assertEqual("assertion-observations-incomplete", self.assess()["diagnostic"])

    def test_runtime_evidence_must_match_fresh_hosts_and_enrollment(self):
        self.write_report(output=self.good_output())
        cases = (
            (self.good_log().replace(PROVIDER_DIGEST, "c" * 64), "platform-enrollment-observation-incomplete"),
            (self.good_log().replace('"launcherProcessId": 114,', '"launcherProcessId": 115,'), "managed-process-replacement-unverified"),
            (self.good_log().replace('"processId": 214,', '"processId": 204,'), "managed-process-replacement-unverified"),
            (self.good_log().replace(DIGEST.upper(), "C" * 64), "owning-host-binary-mismatch"),
        )
        for log, category in cases:
            self.log.write_text(log)
            observed = self.assess()
            self.assertFalse(observed["positiveEvidenceEligible"])
            self.assertEqual(category, observed["diagnostic"])

    def test_sdk_bundle_resolution_uses_fresh_embedded_metadata(self):
        dcp = self.repo / "private tool" / "dcp"
        dcp.parent.mkdir()
        dcp.touch()
        generated = self.repo / lane.APPHOST / "obj/Debug/net11.0/Hexalith.Folders.AppHost.AssemblyInfo.cs"
        generated.parent.mkdir(parents=True)
        generated.write_text('[assembly: System.Reflection.AssemblyMetadata("dcpclipath", ('
                             + json.dumps(str(dcp.parent)) + ' +\n"/dcp"))]')
        self.assertEqual(dcp, lane.apphost_dcp(self.repo, "net11.0"))
        generated.write_text(f"// no DCP path: {SENTINEL}")
        with self.assertRaisesRegex(lane.Blocked, "sdk-selected-dcp-unobserved"):
            lane.apphost_dcp(self.repo, "net11.0")

    def test_explicit_bundle_requires_installed_dcp_and_dashboard(self):
        with self.assertRaisesRegex(lane.Blocked, "explicit-aspire-bundle-required"):
            lane.validated_bundle(None)
        with self.assertRaisesRegex(lane.Blocked, "explicit-aspire-bundle-invalid"):
            lane.validated_bundle(self.repo)
        dcp = self.repo / "dcp/dcp"
        dcp.parent.mkdir()
        dcp.touch(mode=0o700)
        dashboard = self.repo / "dashboard/Aspire.Dashboard.dll"
        dashboard.parent.mkdir()
        dashboard.touch()
        self.assertEqual(self.repo, lane.validated_bundle(self.repo))

    def test_human_jwt_keycloak_declaration_comes_from_selected_package(self):
        version = "1.2.3-preview.4"
        self.planned.update(humanJwtKeycloakImageDefaultOwner={"catalogVersion": version})
        package = f"aspire.hosting.keycloak/{version}"
        doc = "lib/net11.0/Aspire.Hosting.Keycloak.xml"
        cache = self.repo / "packages"
        asset = self.repo / lane.APPHOST / "obj/project.assets.json"
        asset.parent.mkdir(parents=True)
        asset.write_text(json.dumps({"libraries": {f"Aspire.Hosting.Keycloak/{version}": {"path": package, "files": [doc]}},
                                     "packageFolders": {str(cache): {}}}))
        lane.record_keycloak_default(self.repo, self.planned)
        self.assertNotIn("appHostHumanJwtKeycloak", self.planned["imageReferences"])
        ref = cache / package / doc
        ref.parent.mkdir(parents=True)
        root = ET.Element("doc")
        members = ET.SubElement(root, "members")
        for key, value in (("Registry", "quay.io"), ("Image", "keycloak/keycloak"), ("Tag", "2.5")):
            member = ET.SubElement(members, "member", name=f"F:Aspire.Hosting.Keycloak.KeycloakContainerImageTags.{key}")
            ET.SubElement(member, "remarks").text = value
        ET.ElementTree(root).write(ref)
        lane.record_keycloak_default(self.repo, self.planned)
        self.assertEqual("quay.io/keycloak/keycloak:2.5", self.planned["imageReferences"]["appHostHumanJwtKeycloak"])


class FixtureContainerTests(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.repo = Path(workspace.name).resolve()
        self.fake = self.repo / "docker-synthetic"
        self.fake.write_text('#!/usr/bin/env python3\nimport json, sys\nprint(json.dumps(sys.argv[1:]))\n')
        self.fake.chmod(0o700)
        self.commands = lane.Commands(self.repo)
        self.images = {"privateBrokerAndStore": "redis:7-alpine", "fixtureForgejo": "codeberg.org/forgejo/forgejo:1.2.3"}
        with patch.object(lane.shutil, "which", return_value=str(self.fake)):
            self.fixture = lane.FixtureContainers(self.commands, self.repo, lane.SCENARIOS[0], self.images)

    def test_shim_tags_only_reviewed_fixture_starts_and_seals_after_cleanup(self):
        cases = (
            (["run", "--detach", "--rm", "--name", "folders-durability-1234567890abcdef", "--publish", "127.0.0.1::6379",
              self.images["privateBrokerAndStore"], "redis-server", "--appendonly", "yes"], True),
            (["run", "--detach", "--rm", "--name", "folders-provider-1234567890abcdef", "--publish", "127.0.0.1::3000",
              self.images["fixtureForgejo"]], True),
            (["run", "--detach", "--rm", "--name", "hexalith-run-owned-workload-private", "unrelated"], False),
            (["container", "ls"], False),
        )
        for args, owned in cases:
            with self.subTest(owned=owned, command=args[0]):
                result = subprocess.run([self.fixture.shim / "docker", *args], env=self.fixture.environment,
                                        capture_output=True, check=True)
                expected = [args[0], "--label", self.fixture.label, *args[1:]] if owned else args
                self.assertEqual(expected, json.loads(result.stdout))
        (self.fixture.shim / "sealed").touch()
        result = subprocess.run([self.fixture.shim / "docker", *cases[0][0]], env=self.fixture.environment, capture_output=True)
        self.assertNotEqual(0, result.returncode)
        self.assertFalse(result.stdout)

    def simulate_cleanup(self, *, match=True, lingering=False):
        identities = ["a" * 64, "b" * 64]
        names = ["/folders-durability-1234567890abcdef", "/folders-provider-1234567890abcdef"]
        seen = []

        def fake_command(args, repo, ledger, *, public):
            self.assertNotIn(self.fixture.token, " ".join(public))
            seen.append(args)
            listing = [command for command in seen if command[2] == "ls"]
            data = ""
            if args[2] == "ls":
                self.assertIn(f"label={self.fixture.label}", args)
                data = "\n".join(identities) if len(listing) == 1 or lingering else ""
            elif args[2] == "inspect":
                index = identities.index(args[-1])
                data = " ".join(map(json.dumps, (args[-1], names[index], self.fixture.token if match else SENTINEL)))
            output = self.repo / f"docker-{len(seen)}.log"
            output.write_text(data)
            return lane.Result(0, None, output)

        return identities, seen, patch.object(self.commands, "run", fake_command)

    def test_cleanup_revalidates_ownership_removes_exact_ids_and_proves_empty(self):
        identities, seen, docker = self.simulate_cleanup()
        with docker, patch.object(lane.time, "sleep"):
            proof = self.fixture.cleanup([])
        self.assertEqual({"verified": True, "runnerRemovedCount": 2, "remainingCount": 0}, proof)
        self.assertEqual(identities, [command[-1] for command in seen if command[2] == "rm"])

    def test_cleanup_never_removes_an_unverified_id(self):
        _, seen, docker = self.simulate_cleanup(match=False)
        with docker, self.assertRaisesRegex(lane.Blocked, "fixture-cleanup-ownership-unverified"):
            self.fixture.cleanup([])
        self.assertFalse(any(command[2] == "rm" for command in seen))

    def test_cleanup_fails_when_labeled_containers_remain(self):
        _, _, docker = self.simulate_cleanup(lingering=True)
        with docker, patch.object(lane.time, "sleep"), self.assertRaisesRegex(lane.Blocked, "fixture-cleanup-remains"):
            self.fixture.cleanup([])

    def test_cleanup_tolerates_auto_removal_between_list_and_inspect_or_rm(self):
        identity = "a" * 64
        name = "/folders-durability-1234567890abcdef"
        for phase in ("inspect", "rm"):
            with self.subTest(phase=phase):
                seen = []

                def fake_command(args, repo, ledger, *, public):
                    seen.append(args)
                    output = self.repo / f"race-{phase}-{len(seen)}.log"
                    if args[2] == "ls":
                        listing = [cmd for cmd in seen if cmd[2] == "ls"]
                        output.write_text(identity if len(listing) == 1 else "")
                        return lane.Result(0, None, output)
                    if args[2] == "inspect":
                        if phase == "inspect":
                            output.write_text("No such container")
                            return lane.Result(1, None, output)
                        output.write_text(" ".join(map(json.dumps, (identity, name, self.fixture.token))))
                        return lane.Result(0, None, output)
                    output.write_text("removal already in progress")
                    return lane.Result(1, None, output)

                with patch.object(self.commands, "run", fake_command), patch.object(lane.time, "sleep"):
                    proof = self.fixture.cleanup([])
                self.assertEqual({"verified": True, "runnerRemovedCount": 0, "remainingCount": 0}, proof)
                if phase == "inspect":
                    self.assertFalse(any(cmd[2] == "rm" for cmd in seen))

    def test_cleanup_fails_when_rm_fails_and_container_remains(self):
        identity = "a" * 64
        name = "/folders-durability-1234567890abcdef"
        seen = []

        def fake_command(args, repo, ledger, *, public):
            seen.append(args)
            output = self.repo / f"rm-fail-{len(seen)}.log"
            if args[2] == "ls":
                output.write_text(identity)
                return lane.Result(0, None, output)
            if args[2] == "inspect":
                output.write_text(" ".join(map(json.dumps, (identity, name, self.fixture.token))))
                return lane.Result(0, None, output)
            output.write_text("permission denied")
            return lane.Result(1, None, output)

        with patch.object(self.commands, "run", fake_command), patch.object(lane.time, "sleep"):
            with self.assertRaisesRegex(lane.Blocked, "fixture-cleanup-remove-failed"):
                self.fixture.cleanup([])

    def test_cancellation_during_allocation_still_drains_owned_launcher(self):
        child = Mock(returncode=-15)

        def allocate(*_, **__):
            signal.raise_signal(signal.SIGINT)
            return child

        ledger = []
        with patch.object(lane.subprocess, "Popen", side_effect=allocate), patch.object(self.commands, "stop") as stop:
            with self.assertRaises(lane.Cancelled):
                self.commands.run(["launcher"], self.repo, ledger, owned=True)
        stop.assert_called_once_with(child, True)
        self.assertEqual("cancelled", ledger[0]["status"])

    def test_cancellation_during_timeout_teardown_finishes_reaping_and_records_timeout(self):
        child = Mock(pid=4242, returncode=-15)
        child.wait.side_effect = [
            subprocess.TimeoutExpired(["launcher"], 1),
            lane.Cancelled(),
            -15,
        ]
        ledger = []
        with patch.object(lane.subprocess, "Popen", return_value=child):
            with self.assertRaises(lane.Cancelled):
                self.commands.run(["launcher"], self.repo, ledger, timeout=1, owned=True)
        child.terminate.assert_called_once()
        self.assertEqual(3, child.wait.call_count)
        self.assertEqual("command-timeout", ledger[0]["status"])
        self.assertEqual(-15, ledger[0]["exitCode"])

    def test_native_daprd_must_match_catalog_runtime_pin(self):
        bundle = self.repo / "bundle"
        (bundle / "dcp").mkdir(parents=True)
        (bundle / "dcp/dcp").touch(mode=0o700)
        (bundle / "dashboard").mkdir()
        (bundle / "dashboard/Aspire.Dashboard.dll").touch()
        fake_home = self.repo / "home"
        daprd = fake_home / ".dapr/bin/daprd"
        daprd.parent.mkdir(parents=True)
        daprd.write_bytes(b"synthetic-daprd")

        def fake_run(args, repo, ledger, **kwargs):
            output = self.repo / f"tool-{len(ledger)}.log"
            if args == ["aspire", "--version"]:
                output.write_text("17.0.1\n")
            elif args == ["dapr", "--version"]:
                output.write_text("CLI version: 1.19.1\nRuntime version: 1.19.3\n")
            elif args == [str(daprd), "--version"]:
                output.write_text("1.19.3\n")
            else:
                self.fail(f"Unexpected command after daprd catalog mismatch: {args}")
            return lane.Result(0, None, output)

        planned = {"daprCliCatalogVersion": "1.19.1", "daprControlPlaneCatalogTag": "1.19.2"}
        tools = {}
        with (
            patch.object(lane.Path, "home", return_value=fake_home),
            patch.object(self.commands, "run", side_effect=fake_run),
            self.assertRaisesRegex(lane.Blocked, "native-daprd-catalog-mismatch"),
        ):
            lane.local_runtime(self.commands, self.repo, [], planned, tools, bundle)
        self.assertEqual("1.19.3", tools["daprdBinary"]["version"])


class SourceSelectionTests(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.tmp = Path(workspace.name).resolve()
        self.repo = self.tmp / "source"
        self.repo.mkdir()
        self.commit(self.repo)
        self.owners = sorted(lane.REQUIRED_OWNERS)
        declarations = []
        for owner in self.owners:
            path = self.repo / owner
            path.mkdir(parents=True)
            pin = self.commit(path)
            self.git(self.repo, "update-index", "--add", "--cacheinfo", f"160000,{pin},{owner}")
            declarations.append(f'[submodule "{path.name}"]\n\tpath = {owner}\n\turl = {SENTINEL}\n')
        (self.repo / ".gitmodules").write_text("".join(declarations))
        self.git(self.repo, "add", ".gitmodules")
        self.git(self.repo, "commit", "-qm", "record synthetic gitlinks")
        self.scratch = self.tmp / "private-command-output"
        self.scratch.mkdir()
        self.commands = lane.Commands(self.scratch)
        self.receipt = lane.new_receipt()

    @staticmethod
    def git(repo, *args):
        return subprocess.run(["git", "-c", "user.name=Test", "-c", "user.email=test@example.invalid",
                               "-c", "core.hooksPath=/dev/null", *args], cwd=repo, check=True,
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True).stdout.strip()

    @classmethod
    def commit(cls, repo):
        cls.git(repo, "init", "-q")
        (repo / "tracked").write_text("synthetic source")
        (repo / ".gitignore").write_text("/bin/\n")
        cls.git(repo, "add", "tracked", ".gitignore")
        cls.git(repo, "commit", "-qm", "synthetic source")
        return cls.git(repo, "rev-parse", "HEAD")

    def pins(self):
        return lane.source_pins(self.commands, self.repo, [], self.receipt)

    def test_clean_snapshot_materializes_only_committed_root_and_owner_inputs(self):
        path = self.repo / self.owners[0] / "bin"
        path.mkdir()
        (path / "prebuilt.dll").write_text(SENTINEL)
        pins = self.pins()
        checkout = self.scratch / "checkout"
        lane.disposable_checkout(self.commands, self.repo, checkout, pins, [], self.receipt)
        self.assertFalse((checkout / self.owners[0] / "bin/prebuilt.dll").exists())
        for owner, revision in pins.items():
            self.assertEqual({"expectedRevision": revision, "observedRevision": revision,
                              "snapshotRevision": revision, "status": "matched"}, self.receipt["owners"][owner])

    def test_source_metadata_uses_captured_revision_and_snapshot_rechecks_gitlinks(self):
        ledger = []
        pins = lane.source_pins(self.commands, self.repo, ledger, self.receipt)
        revision = self.receipt["root"]["observedRevision"]
        self.assertTrue(any(f"{revision}:.gitmodules" in item["argv"] for item in ledger))
        self.assertTrue(any("ls-tree" in item["argv"] and revision == item["argv"][-1] for item in ledger))
        with self.assertRaisesRegex(lane.Blocked, "disposable-checkout-gitlinks-mismatch"):
            lane.disposable_checkout(self.commands, self.repo, self.scratch / "checkout",
                                     pins | {self.owners[0]: "f" * 40}, [], self.receipt)

    def test_root_drift_blocks_before_runtime(self):
        (self.repo / "tracked").write_text(SENTINEL)
        with self.assertRaisesRegex(lane.Blocked, "root-worktree-dirty"):
            self.pins()

    def test_ignored_index_drift_is_detected(self):
        self.git(self.repo, "update-index", "--assume-unchanged", "tracked")
        (self.repo / "tracked").write_text(SENTINEL)
        with self.assertRaisesRegex(lane.Blocked, "root-worktree-dirty"):
            self.pins()

    def test_owner_dirty_missing_and_mismatched_are_distinct(self):
        first, second, third = self.owners[:3]
        (self.repo / first / "tracked").write_text(SENTINEL)
        (self.repo / second / ".git").rename(self.tmp / "removed-owner-git")
        self.git(self.repo / third, "commit", "--allow-empty", "-qm", "synthetic drift")
        with self.assertRaisesRegex(lane.Blocked, "owner-worktree-dirty"):
            self.pins()
        self.assertEqual("owner-worktree-dirty", self.receipt["owners"][first]["status"])
        self.assertEqual("owner-checkout-unavailable", self.receipt["owners"][second]["status"])
        self.assertEqual("owner-pin-mismatch", self.receipt["owners"][third]["status"])
        self.assertNotIn(SENTINEL, json.dumps(self.receipt))

    def test_unavailable_dotnet_stops_at_exact_preparation_stage(self):
        scratch = self.tmp / "lane-scratch"
        scratch.mkdir()
        plan = {"dotnetSdk": {"declaredVersion": "11.0.100", "rollForward": "latestPatch"}}
        with patch.object(lane, "composition", return_value=("6.0.0", plan)), patch.object(
            lane, "version_command", side_effect=lane.Blocked("command-unavailable")
        ):
            exit_code = lane.run_lane(self.repo, scratch, self.receipt)
        self.assertEqual(1, exit_code)
        self.assertEqual({"id": "dotnet-sdk", "diagnostic": "command-unavailable"}, self.receipt["firstBlockedStage"])
        self.assertFalse(self.receipt["positiveEvidenceEligible"])
        self.assertTrue(all(item["status"] == "not-run" for item in self.receipt["scenarios"]))

    def test_both_exact_selections_are_attempted_after_preparation_even_on_first_failure(self):
        scratch = self.tmp / "lane-scratch"
        scratch.mkdir()
        attempts = []
        invoke = lane.Commands.run

        def fake_child_call(commands, args, cwd, ledger, **options):
            if args[0] == "git":
                return invoke(commands, args, cwd, ledger, **options)
            if options.get("owned"):
                attempts.append((args, options))
                return lane.Result(-15, "command-timeout", None)
            return lane.Result(0, None, None)

        def prepare_fake_artifact(commands, repo, ledger, planned, tools, artifacts, bundle):
            assembly = "not-an-executable-assembly.dll"
            (repo / assembly).write_text(SENTINEL)
            artifacts["xunitAssembly"] = lane.sha256(repo / assembly)
            return assembly

        images = {"privateBrokerAndStore": "redis:7-alpine", "fixtureForgejo": "codeberg.org/forgejo/forgejo:1.2.3"}
        with (
            patch.object(lane, "composition", return_value=("6.0.0", {"imageReferences": images})),
            patch.object(lane, "dotnet_sdk"), patch.object(lane, "local_runtime", return_value=self.tmp / "synthetic bundle"),
            patch.object(lane, "fresh_artifacts", side_effect=prepare_fake_artifact),
            patch.object(lane.Commands, "run", fake_child_call),
            patch.object(lane.shutil, "which", return_value="/synthetic/docker"),
            patch.object(lane.time, "sleep"),
        ):
            self.assertEqual(1, lane.run_lane(self.repo, scratch, self.receipt))
        self.assertEqual([scenario.method for scenario in lane.SCENARIOS],
                         [args[args.index("-method") + 1] for args, _ in attempts])
        self.assertEqual(2, len({args[-1] for args, _ in attempts}))
        for args, options in attempts:
            self.assertEqual(lane.LAUNCHER, args[2])
            self.assertEqual(["-explicit", "on"], args[args.index("-explicit"):args.index("-explicit") + 2])
            self.assertEqual("true", options["env"]["HEXALITH_FOLDERS_RUN_ASPIRE_INTEGRATION"])
        self.assertFalse(self.receipt["positiveEvidenceEligible"])
        self.assertTrue(all(item["status"] == "failed" for item in self.receipt["scenarios"]))
        self.assertTrue(all(item["diagnostic"] == "command-timeout" for item in self.receipt["scenarios"]))
        self.assertTrue(all(item["fixtureContainerCleanup"]["verified"] for item in self.receipt["scenarios"]))

    def test_cleanup_failure_and_cancellation_preserve_primary_scenario_diagnostic(self):
        images = {"privateBrokerAndStore": "redis:7-alpine", "fixtureForgejo": "codeberg.org/forgejo/forgejo:1.2.3"}
        invoke = lane.Commands.run

        def prepare_fake_artifact(commands, repo, ledger, planned, tools, artifacts, bundle):
            assembly = "not-an-executable-assembly.dll"
            (repo / assembly).write_text(SENTINEL)
            artifacts["xunitAssembly"] = lane.sha256(repo / assembly)
            return assembly

        cases = (
            ("timeout-and-cleanup-fail", lane.Result(-15, "command-timeout", None),
             [lane.Blocked("fixture-cleanup-remains"), lane.Blocked("fixture-cleanup-remains")],
             "command-timeout", "fixture-cleanup-remains", "failed"),
            ("pass-and-cancel-during-cleanup-fail", lane.Result(0, None, None),
             [lane.Cancelled(), lane.Blocked("fixture-cleanup-remains")],
             "fixture-container-cleanup-unverified", "fixture-cleanup-remains", "not-run"),
        )
        for name, scenario_result, cleanup_effects, expected_diag, expected_cleanup_diag, second_status in cases:
            with self.subTest(case=name):
                scratch = self.tmp / f"lane-{name}"
                scratch.mkdir()
                receipt = lane.new_receipt()

                def fake_child_call(commands, args, cwd, ledger, **options):
                    if args[0] == "git":
                        return invoke(commands, args, cwd, ledger, **options)
                    if options.get("owned"):
                        return scenario_result
                    return lane.Result(0, None, None)

                def fake_assess(scenario, result, report, repo, planned, artifacts, observation):
                    if result.failure:
                        observation.update(status="failed", diagnostic=result.failure)
                    else:
                        observation.update(status="passed", positiveEvidenceEligible=True)

                with (
                    patch.object(lane, "composition", return_value=("6.0.0", {"imageReferences": images})),
                    patch.object(lane, "dotnet_sdk"),
                    patch.object(lane, "local_runtime", return_value=self.tmp / "synthetic bundle"),
                    patch.object(lane, "fresh_artifacts", side_effect=prepare_fake_artifact),
                    patch.object(lane.Commands, "run", fake_child_call),
                    patch.object(lane, "assess_scenario", side_effect=fake_assess),
                    patch.object(lane.FixtureContainers, "cleanup", side_effect=cleanup_effects),
                    patch.object(lane.shutil, "which", return_value="/synthetic/docker"),
                ):
                    self.assertEqual(1, lane.run_lane(self.repo, scratch, receipt))
                first, second = receipt["scenarios"]
                self.assertEqual("failed", first["status"])
                self.assertFalse(first["positiveEvidenceEligible"])
                self.assertEqual(expected_diag, first["diagnostic"])
                self.assertEqual({"verified": False, "diagnostic": expected_cleanup_diag}, first["fixtureContainerCleanup"])
                self.assertEqual(second_status, second["status"])


if __name__ == "__main__":
    unittest.main()
