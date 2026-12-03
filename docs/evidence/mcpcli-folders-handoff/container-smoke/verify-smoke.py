#!/usr/bin/env python3
"""Check signed callbacks and scratch-key visibility without issuing any Folders commands."""

import base64
import hashlib
import hmac
import json
import os
import re
import secrets
import subprocess
import sys
import time
import urllib.error
import urllib.request

APPS = ("eventstore", "tenants", "folders", "folders-workers")
QUERY = "Hexalith.Folders.Queries.ListFolderAclEntries"


def listener_port(resources, app):
    # --isolated can remap the requested ports. Use the actual host-side daprd
    # target from the selected AppHost's generated CLI resource, not the model pin.
    matches = [item for item in resources if item.get("displayName") == app + "-dapr-cli"
               and item.get("resourceType") == "Executable" and item.get("state") == "Running"]
    if len(matches) != 1:
        raise RuntimeError(f"Aspire did not report one running Dapr executable for {app}")
    args = matches[0]["properties"]["resource.appArgs"]

    def option(name):
        if not isinstance(args, list) or args.count(name) != 1 or args.index(name) == len(args) - 1:
            raise RuntimeError(f"Aspire did not report a unique {name} for {app}")
        return str(args[args.index(name) + 1])

    port = option("--dapr-http-port")
    if option("--app-id") != app or not port.isascii() or not port.isdecimal() or not 1 <= int(port) <= 65535:
        raise RuntimeError(f"Aspire reported an unexpected app ID or listener port for {app}")
    return int(port)


def request(app, ports, path, expected, method="GET", body=None, assertion=None):
    headers = {"dapr-api-token": os.environ["FOLDERS_SMOKE_DAPR_API_TOKEN"]}
    if body is not None:
        headers["Content-Type"] = "application/json"
    if assertion is not None:
        headers["X-Hexalith-Workload-Assertion"] = assertion
    data = None if body is None else json.dumps(body).encode()
    message = urllib.request.Request(
        f"http://127.0.0.1:{ports[app]}/v1.0/{path}", data=data, headers=headers, method=method
    )
    try:
        # Never route a Dapr API token or signed assertion through a proxy.
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        with opener.open(message, timeout=10) as response:
            status = response.status
            document = response.read()
    except urllib.error.HTTPError as error:
        status = error.code
        document = b""
    if status != expected:
        raise RuntimeError(f"{app} {method} {path.split('/')[0]} returned {status}, expected {expected}")
    return json.loads(document) if expected == 200 and document else None


def assertion():
    def b64(data):
        return base64.urlsafe_b64encode(data).rstrip(b"=")

    now = int(time.time())
    claims = {
        "iss": "mcpcli-live-tests", "aud": "folders", "azp": "eventstore",
        "eventstore:operation": "domain-service:metadata", "eventstore:surface": "service",
        "iat": now, "nbf": now, "exp": now + 60, "jti": secrets.token_hex(16),
    }
    message = b".".join(b64(json.dumps(item).encode()) for item in ({"alg": "HS256", "typ": "JWT"}, claims))
    key = os.environ["FOLDERS_SMOKE_SIGNING_KEY"].encode()
    return b".".join((message, b64(hmac.new(key, message, hashlib.sha256).digest()))).decode()


def verify_metadata(metadata, app):
    actual = {component["name"]: component["type"] for component in metadata["components"]}
    if metadata["id"] != app or actual.get("statestore") != "state.redis" or actual.get("pubsub") != "pubsub.redis":
        raise RuntimeError(f"{app} does not expose the selected Dapr app id and components")


def verify_tenants_transport(resources):
    tenants = [item for item in resources
               if item.get("displayName") == "tenants" and item.get("resourceType") == "Container"]
    if len(tenants) != 1 or tenants[0].get("state") != "Running":
        sys.exit("Aspire did not report one running Tenants container")
    instance = tenants[0]["name"]
    if not re.fullmatch(r"tenants-[a-z0-9]+", instance):
        sys.exit("Aspire did not report an isolated Tenants container name")
    # Resolve the selected endpoint inside the actual container. Never copy the process's
    # credentials or environment out of it, and do not let an HTTP proxy see the token.
    command = 'wget -Y off -T 10 -qO- --header="dapr-api-token: $DAPR_API_TOKEN" "${DAPR_HTTP_ENDPOINT:?}/v1.0/metadata"'
    evidence = {}
    for path in ("runnerToSidecar", "tenantsContainerToSidecar"):
        try:
            if path == "runnerToSidecar":
                metadata = request("tenants", {"tenants": listener_port(resources, "tenants")}, "metadata", 200)
            else:
                result = subprocess.run(["docker", "exec", instance, "sh", "-ec", command], check=True,
                                        timeout=15, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
                metadata = json.loads(result.stdout)
            verify_metadata(metadata, "tenants")
            evidence[path] = "authenticated-metadata-verified"
        except urllib.error.URLError as error:
            evidence[path] = type(error.reason).__name__
        except (RuntimeError, ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError) as error:
            evidence[path] = type(error).__name__
    print(json.dumps(evidence, indent=2))
    if any(value != "authenticated-metadata-verified" for value in evidence.values()):
        sys.exit("Tenants Dapr transport did not pass on both paths")


def main(resources):
    ports = {app: listener_port(resources, app) for app in APPS}
    for app in APPS:
        verify_metadata(request(app, ports, "metadata", 200), app)

    metadata_path = "invoke/folders/method/admin/operational-index-metadata"
    request("eventstore", ports, metadata_path, 401, "POST", {"domains": ["folders"]})
    response = request("eventstore", ports, metadata_path, 200, "POST", {"domains": ["folders"]}, assertion())
    if not any(domain["domain"] == "folders" and QUERY in domain["queryTypes"] for domain in response["domains"]):
        raise RuntimeError("The signed receiver callback did not report the expected query wire name")

    # A disposable marker is written from the worker and fetched with the server's different app ID.
    # This proves the read-model store coordinates and shared key mode without executing any ACL changes.
    key = "folders-image-smoke-" + secrets.token_hex(16)
    value = {"probe": secrets.token_hex(16)}
    request("folders-workers", ports, "state/statestore", 204, "POST",
            [{"key": key, "value": value, "metadata": {"ttlInSeconds": "120"}}])
    try:
        if request("folders", ports, f"state/statestore/{key}", 200) != value:
            raise RuntimeError("The receiver cannot read the worker's shared-store marker")
    finally:
        request("folders-workers", ports, f"state/statestore/{key}", 204, "DELETE")
    request("folders", ports, f"state/statestore/{key}", 204)
    print(json.dumps({"signedCallback": "passed", "unsignedCallback": "refused",
                      "receiverQueryWireName": QUERY, "sharedReadModelKey": "verified-and-removed",
                      "scopedStateStoreAndPubSub": list(APPS)}, indent=2))


if __name__ == "__main__":
    try:
        if sys.argv[1:] == ["tenants-transport"]:
            verify_tenants_transport(json.load(sys.stdin)["resources"])
        elif not sys.argv[1:]:
            main(json.load(sys.stdin)["resources"])
        else:
            sys.exit("Usage: verify-smoke.py [tenants-transport]")
    except (RuntimeError, ValueError, KeyError, urllib.error.URLError, TimeoutError) as error:
        sys.exit(f"Folders startup boundary check failed ({type(error).__name__}): {error}")
