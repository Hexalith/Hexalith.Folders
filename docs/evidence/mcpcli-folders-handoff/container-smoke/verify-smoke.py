#!/usr/bin/env python3
"""Check signed callbacks and scratch-key visibility without issuing any Folders commands."""

import base64
import hashlib
import hmac
import json
import os
import secrets
import sys
import time
import urllib.error
import urllib.request

PORTS = {"eventstore": 3501, "tenants": 3502, "folders": 3503, "folders-workers": 3504}
QUERY = "Hexalith.Folders.Queries.ListFolderAclEntries"


def request(app, path, expected, method="GET", body=None, assertion=None):
    headers = {"dapr-api-token": os.environ["FOLDERS_SMOKE_DAPR_API_TOKEN"]}
    if body is not None:
        headers["Content-Type"] = "application/json"
    if assertion is not None:
        headers["X-Hexalith-Workload-Assertion"] = assertion
    data = None if body is None else json.dumps(body).encode()
    message = urllib.request.Request(
        f"http://127.0.0.1:{PORTS[app]}/v1.0/{path}", data=data, headers=headers, method=method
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


def main():
    for app in PORTS:
        metadata = request(app, "metadata", 200)
        actual = {component["name"]: component["type"] for component in metadata["components"]}
        if metadata["id"] != app or actual.get("statestore") != "state.redis" or actual.get("pubsub") != "pubsub.redis":
            raise RuntimeError(f"{app} does not expose the selected Dapr app id and components")

    metadata_path = "invoke/folders/method/admin/operational-index-metadata"
    request("eventstore", metadata_path, 401, "POST", {"domains": ["folders"]})
    response = request("eventstore", metadata_path, 200, "POST", {"domains": ["folders"]}, assertion())
    if not any(domain["domain"] == "folders" and QUERY in domain["queryTypes"] for domain in response["domains"]):
        raise RuntimeError("The signed receiver callback did not report the expected query wire name")

    # A disposable marker is written from the worker and fetched with the server's different app ID.
    # This proves the read-model store coordinates and shared key mode without executing any ACL changes.
    key = "folders-image-smoke-" + secrets.token_hex(16)
    value = {"probe": secrets.token_hex(16)}
    request("folders-workers", "state/statestore", 204, "POST",
            [{"key": key, "value": value, "metadata": {"ttlInSeconds": "120"}}])
    try:
        if request("folders", f"state/statestore/{key}", 200) != value:
            raise RuntimeError("The receiver cannot read the worker's shared-store marker")
    finally:
        request("folders-workers", f"state/statestore/{key}", 204, "DELETE")
    request("folders", f"state/statestore/{key}", 204)
    print(json.dumps({"signedCallback": "passed", "unsignedCallback": "refused",
                      "receiverQueryWireName": QUERY, "sharedReadModelKey": "verified-and-removed",
                      "scopedStateStoreAndPubSub": list(PORTS)}, indent=2))


if __name__ == "__main__":
    try:
        main()
    except (RuntimeError, ValueError, KeyError, urllib.error.URLError, TimeoutError) as error:
        sys.exit(f"Folders startup boundary check failed ({type(error).__name__}): {error}")
