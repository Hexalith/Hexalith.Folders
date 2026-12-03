#!/usr/bin/env python3
"""Exercise both unmodified McpCli heads via real authenticated catalog discovery."""
from base64 import urlsafe_b64decode
from contextlib import contextmanager
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import tempfile
from threading import Thread
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import Request, urlopen

from run_loopback import HeadProcess, _call_args


@contextmanager
def observe_gateway(origin, bearer, calls):
    """Count methods and forward catalog reads without replacing the Gateway response."""
    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *_):
            pass

        def do_GET(self):
            calls["get"] += 1
            if (self.path != "/api/v1/routing/catalog"
                    or self.headers.get("Authorization") != "Bearer " + bearer):
                self.send_error(502)
                return
            request = Request(origin.rstrip("/") + self.path, headers={"Authorization": "Bearer " + bearer})
            try:
                reply = urlopen(request, timeout=15)
            except HTTPError as error:
                reply = error
            with reply:
                raw = reply.read()
                calls["statuses"].append(reply.status)
                self.send_response(reply.status)
                self.send_header("Content-Type", reply.headers.get("Content-Type", "application/json"))
                self.send_header("Content-Length", str(len(raw)))
                if reply.headers.get("Cache-Control"):
                    self.send_header("Cache-Control", reply.headers["Cache-Control"])
                self.end_headers()
                self.wfile.write(raw)

        def do_POST(self):
            # Unexpected submissions are recorded and the qualification fails. Do not send
            # unintended mutating traffic from the discovery probe.
            calls["post"] += 1
            self.send_error(502)

    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        worker = Thread(target=server.serve_forever)
        worker.start()
        try:
            yield f"http://127.0.0.1:{server.server_port}/"
        finally:
            server.shutdown()
            worker.join()


def require(condition, stage):
    if not condition:
        raise RuntimeError(stage)


def main():
    gateway = os.environ["FOLDERS_K12_GATEWAY"]
    bearer = os.environ["FOLDERS_K12_AGENT_TOKEN"]
    require(urlsplit(gateway).hostname in ("127.0.0.1", "::1", "localhost"), "non-isolated gateway")
    payload_segment = bearer.split(".")[1]
    claims = json.loads(urlsafe_b64decode(payload_segment + "=" * (-len(payload_segment) % 4)))
    require(claims["eventstore:surface"] == "agent", "expected issuer-bound agent")
    tenant = claims["eventstore:tenant"]
    if isinstance(tenant, list):
        require(len(tenant) == 1, "expected isolated tenant")
        tenant = tenant[0]
    calls = {"get": 0, "post": 0, "statuses": []}
    control = "folders.create-folder"
    denied = {
        "folders.archive-folder": {"archiveReasonCode": "caller_requested"},
        "folders.mutate-files": {
            "workspaceId": "opaque_WorkspaceAbC0123456", "taskId": "opaque_task_abc012345678",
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
    with tempfile.TemporaryDirectory(prefix="mcpcli-k12-") as home, observe_gateway(gateway, bearer, calls) as destination:
        head = HeadProcess(Path(os.environ["FOLDERS_K12_MCPCLI_HOST"]).resolve(), home, 15)
        head.env["EVENTSTORE_TOKEN"] = bearer
        head.env.pop("FOLDERS_K12_AGENT_TOKEN", None)
        head.allow_extensions({"taskId"}, gateway=destination, issuer=claims["iss"], token_source="bearer-env")
        # No url override on either head. Such an override would issue a loopback test token.
        cli_exit, cli_catalog = head.cli(["operations", "folders", "--strict"])
        mcp_error, mcp_catalog = head.mcp("list_operations", {"module": "folders"})
        require(cli_exit == 0 and not mcp_error and cli_catalog == mcp_catalog, "connected list parity")
        names = {entry["name"] for entry in cli_catalog["operations"]}
        require(control in names and not names.intersection(denied), "connected visibility")
        cli_exit, cli_description = head.cli(["describe", control, "--strict"])
        mcp_error, mcp_description = head.mcp("describe_operation", {"operation": control})
        require(cli_exit == 0 and not mcp_error and cli_description == mcp_description, "eligible description")
        for operation, payload in denied.items():
            cli_exit, cli_description = head.cli(["describe", operation, "--strict"])
            mcp_error, mcp_description = head.mcp("describe_operation", {"operation": operation})
            require(cli_exit == 2 and mcp_error and cli_description == mcp_description
                    and cli_description["error"]["code"] == "unknown_operation", "restricted description")
            folder = "opaque_FolderAbC0123456789"
            args, tool, mcp_args = _call_args({
                "kind": "command",
                "operation": operation,
                "payload": dict(payload, folderId=folder, idempotencyKey="01ARZ3NDEKTSV4RRFFQ69G5FAV"),
                "envelope": {"aggregateId": folder, "extensions": {"taskId": "opaque_task_abc012345678"}},
            })
            cli_exit, cli_response = head.cli(args, tenant=tenant)
            mcp_error, mcp_response = head.mcp(tool, mcp_args, tenant=tenant)
            require(cli_exit == 2 and mcp_error and cli_response == mcp_response
                    and cli_response["error"]["code"] == "unknown_operation", "restricted submission")
        require(calls["get"] >= 2 and len(calls["statuses"]) == calls["get"]
                and set(calls["statuses"]) == {200} and calls["post"] == 0, "Gateway methods")
    print(json.dumps({"bothHeads": "passed", "control": control, "restricted": sorted(denied),
                      "submission": "unknown_operation", "gatewayMetadataGets": calls["get"],
                      "gatewayPosts": calls["post"]}))


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        # Child errors can contain arbitrary stdout/stderr. Never retain their raw details.
        message = str(error) if type(error) is RuntimeError else type(error).__name__
        print(json.dumps({"bothHeads": "failed", "stage": message}))
        raise SystemExit(1) from None
