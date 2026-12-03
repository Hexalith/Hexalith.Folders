#!/usr/bin/env python3
"""Check both real McpCli heads with synthetic inputs and a local recording Gateway."""

import argparse
import json
from pathlib import Path
import tempfile

from run_loopback import HeadProcess, ReplayGateway, _call_args, _routing_catalog_bytes


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("host", type=Path)
    parser.add_argument("--published-positive-control", action="store_true")
    args = parser.parse_args()
    published = args.published_positive_control

    folder_id = "opaque_FolderAbC0123456789"
    key = "01ARZ3NDEKTSV4RRFFQ69G5FAV"
    task_id = "opaque_task_abc012345678"
    payloads = {
        "folders.archive-folder": {"archiveReasonCode": "caller_requested"},
        "folders.mutate-files": {
            "workspaceId": "opaque_WorkspaceAbC0123456", "taskId": task_id,
            "changes": [{
                "fileOperationKind": "remove", "transportOperation": "metadataOnlyRemoval",
                "operationId": "opaque_OperationAbC0123456",
                "expectedFileVersion": 1, "expectedLockFence": 1,
                "pathMetadata": {
                    "normalizedPath": "synthetic.txt", "displayName": "synthetic.txt",
                    "pathPolicyClass": "metadata_only", "unicodeNormalization": "NFC",
                },
            }],
        },
    }

    with tempfile.TemporaryDirectory() as home:
        head = HeadProcess(args.host.resolve(), home, 20)
        head.allow_extensions({"taskId"})
        cli_exit, cli_catalog = head.cli(["operations", "folders", "--strict"])
        mcp_error, mcp_catalog = head.mcp("list_operations", {"module": "folders"})
        assert cli_exit == 0 and not mcp_error and cli_catalog == mcp_catalog, (cli_catalog, mcp_catalog)
        names = [entry["name"] for entry in cli_catalog["operations"]]
        assert len(names) == len(set(names)) == (41 if published else 39), names
        assert {"folders.create-folder", "folders.grant-folder-access", "folders.list-folder-acl-entries"} <= set(names)
        for name in payloads:
            assert (name in names) == published, name
        print(json.dumps({"discovery": len(names), "headsEqual": True, "published": published}))

        catalog_bytes = _routing_catalog_bytes(head)
        assert catalog_bytes is not None, "A configured Gateway must serve routing metadata."
        routes = {route["messageType"] for route in json.loads(catalog_bytes)["operations"]}
        assert {"Hexalith.Folders.Commands.ArchiveFolder", "Hexalith.Folders.Commands.MutateFiles"} <= routes
        if published:
            return

        with ReplayGateway([], catalog_bytes=catalog_bytes) as gateway:
            status, cli_connected = head.cli(["operations", "folders", "--strict"], url=gateway.url)
            error, mcp_connected = head.mcp("list_operations", {"module": "folders"}, url=gateway.url)
            assert status == 0 and not error and cli_connected == mcp_connected, (cli_connected, mcp_connected)
            connected = {row["name"]: row for row in cli_connected["operations"]}
            exposure_blockers = sorted(set(payloads) & connected.keys())
            for name in payloads:
                operation = connected.get(name)
                if operation is not None:
                    assert operation["executable"] is False, operation
                    assert operation["nonExecutableReason"] == "unknown_operation", operation
                print(json.dumps({"operation": name, "connectedDiscoveryVisible": operation is not None,
                                  "connectedDiscoveryExecutable": False}))

            for name, fields in payloads.items():
                status, cli_description = head.cli(["describe", name, "--strict"])
                error, mcp_description = head.mcp("describe_operation", {"operation": name})
                assert status == 2 and error and cli_description == mcp_description, (cli_description, mcp_description)
                assert cli_description["error"]["code"] == "unknown_operation", cli_description

                cli_args, tool, mcp_args = _call_args({
                    "kind": "command", "operation": name,
                    "payload": dict(fields, folderId=folder_id, idempotencyKey=key),
                    "envelope": {"aggregateId": folder_id, "extensions": {"taskId": task_id}},
                })
                status, cli_result = head.cli(cli_args, url=gateway.url, tenant="synthetic-tenant")
                error, mcp_result = head.mcp(tool, mcp_args, url=gateway.url, tenant="synthetic-tenant")
                assert status == 2 and error and cli_result == mcp_result, (cli_result, mcp_result)
                assert cli_result["error"]["code"] == "unknown_operation", cli_result
                print(json.dumps({"operation": name, "cliExit": status, "mcpIsError": error,
                                  "offlineDescribeAndConnectedSubmit": "unknown_operation"}))
            gateway.assert_consumed("AD-23")
            print(json.dumps({"gatewayPosts": len(gateway.captured),
                              "connectedDiscoveryGate": "failed" if exposure_blockers else "passed"}))
            if exposure_blockers:
                raise SystemExit(3)


if __name__ == "__main__":
    main()
