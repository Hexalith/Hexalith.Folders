"""Loopback-only Release proof of transport limits. Never emit response bodies or child logs."""

import base64
import concurrent.futures
import contextlib
import http.client
import http.server
import json
import os
from pathlib import Path
import queue
import secrets
import signal
import socket
import subprocess
import threading
import time
import urllib.parse


ROOT = Path(__file__).resolve().parents[2]
CHANNEL = secrets.token_hex(24)
MARKER = "AKIA" + "SYNTHETIC0000000"


def command(host):
    project = "Hexalith.Folders." + host
    binary = ROOT / "src" / project / "bin" / "Release" / "net11.0" / (project + ".dll")
    if not binary.is_file():
        raise RuntimeError(f"Missing Release binary for {host}")
    return ["dotnet", str(binary)]


def require(condition, stage):
    if not condition:
        raise RuntimeError(f"Failed transport check {stage}")


def b64(value):
    return base64.urlsafe_b64encode(value).rstrip(b"=").decode()


@contextlib.contextmanager
def identity():
    """Issue two ephemeral tenant identities through a loopback-only discovery document."""
    from cryptography.hazmat.primitives import hashes
    from cryptography.hazmat.primitives.asymmetric import padding, rsa

    key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    public = key.public_key().public_numbers()

    class Metadata(http.server.BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_GET(self):
            document = {"issuer": issuer, "jwks_uri": issuer + "/keys"}
            if self.path == "/keys":
                document = {"keys": [{"kty": "RSA", "alg": "RS256", "kid": "test", "use": "sig",
                                      "n": b64(public.n.to_bytes(256, "big")), "e": "AQAB"}]}
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(json.dumps(document).encode())

    with http.server.HTTPServer(("127.0.0.1", 0), Metadata) as server:
        issuer = f"http://127.0.0.1:{server.server_port}"
        thread = threading.Thread(target=server.serve_forever)
        thread.start()
        try:
            header = {"alg": "RS256", "typ": "JWT", "kid": "test"}
            def issue(tenant):
                payload = {"iss": issuer, "aud": "folders", "sub": "actor-a", "eventstore:tenant": tenant,
                           "exp": int(time.time()) + 300}
                data = ".".join(b64(json.dumps(part).encode()) for part in (header, payload))
                return data + "." + b64(key.sign(data.encode(), padding.PKCS1v15(), hashes.SHA256()))

            yield issuer, issue("tenant-a"), issue("tenant-b")
        finally:
            server.shutdown()
            thread.join()


@contextlib.contextmanager
def running(host, issuer, **overrides):
    with socket.socket() as reservation:
        reservation.bind(("127.0.0.1", 0))
        port = reservation.getsockname()[1]
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Development", DOTNET_ENVIRONMENT="Development",
               ASPNETCORE_URLS=f"http://127.0.0.1:{port}", APP_API_TOKEN=CHANNEL,
               Folders__Authentication__Mode="hermetic-test", Folders__Client__BaseAddress="http://127.0.0.1:1",
               Folders__Ingress__RequestHeadersTimeoutSeconds="2", Folders__Ingress__PermitLimit="3",
               Folders__Ingress__ConcurrencyLimit="2")
    if host == "Workers":
        env.update(Folders__Ingress__TimeoutSeconds="2", Folders__Ingress__PermitLimit="10")
    if host == "UI":
        env.update(Folders__Ingress__PermitLimit="4")
    if host == "Server":
        env.update(Folders__Ingress__PermitLimit="5", Folders__ApiRouting__Mode="Coexistence", Folders__Authentication__Authority=issuer, Folders__Authentication__ValidIssuer=issuer,
                   Folders__Authentication__Audience="folders", Folders__Authentication__RequireHttpsMetadata="false")
    env.update(overrides)
    args = command(host)
    process = subprocess.Popen(args, cwd=Path(args[1]).parent, env=env, stdin=subprocess.DEVNULL,
                               stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    leaked = threading.Event()

    def inspect_output():
        # Discard each line immediately. Keep only a boolean, including on failure.
        for line in process.stdout:
            if (MARKER.encode() in line or CHANNEL.encode() in line
                    or base64.b64encode(MARKER.encode()) in line
                    or b"hermetic-test-token" in line
                    or ("%41" + MARKER[1:]).encode() in line):
                leaked.set()

    reader = threading.Thread(target=inspect_output)
    reader.start()
    try:
        for _ in range(300):
            require(process.poll() is None, host + " startup")
            try:
                with socket.create_connection(("127.0.0.1", port), timeout=1):
                    break
            except OSError:
                time.sleep(.1)
        else:
            raise RuntimeError(host + " did not start")
        yield port
    finally:
        if process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=8)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
        reader.join()
        require(not leaked.is_set(), host + " diagnostic screening")


def request(port, path, body=None, headers=None):
    connection = http.client.HTTPConnection("127.0.0.1", port, timeout=12)
    try:
        connection.request("GET" if body is None else "POST", path, body, headers or {})
        response = connection.getresponse()
        return response.status, response.read(1_048_577), response.getheader("Retry-After")
    finally:
        connection.close()


def slow(port, headers):
    with socket.create_connection(("127.0.0.1", port), timeout=12) as client:
        client.sendall(headers)
        return client.recv(256).startswith(b"HTTP/1.1 408")


def check(host):
    with identity() as (issuer, token, other_token), running(host, issuer) as port:
        require(slow(port, b"GET /alive HTTP/1.1\r\nHost: localhost\r\nX-Wait: "), host + " stalled headers")
        if host == "Server":
            path = "/api/v1/folders/folder-a/effective-permissions"
            for value in (MARKER, base64.b64encode(MARKER.encode()).decode(), "%41" + MARKER[1:], "corr-a"):
                status, body, _ = request(port, path, headers={"X-Correlation-Id": value, "X-Tenant-Id": "other"})
                require(status == 401 and (value == "corr-a" or value.encode() not in body), "anonymous denial")
            require(b"corr-a" in body, "benign correlation")
            auth = {"Authorization": "Bearer " + token, "X-Tenant-Id": "tenant-b", "X-Correlation-Id": "corr-a"}
            status, body, _ = request(port, path.replace("/v1/", "/v2/"), headers=auth)
            require(status == 404 and b"folder-a" not in body, f"wrong-tenant denial ({status})")
            for length in (65_536, 65_537):
                status, body, _ = request(port, "/api/v2/folders", b"{}" + b" " * (length - 2),
                                          {**auth, "Content-Type": "application/json"})
                require(status == 404 and b"c4_input_limit_exceeded" not in body,
                        f"wrong-tenant denial before body disclosure {length} ({status})")
            for _ in range(2):
                require(request(port, path, headers=auth)[0] == 403, "historical denial")
            require(request(port, path, headers=auth)[0] == 429, "identity quota")
            require(request(port, path)[0] == 401, "anonymous denial under load")
            other = {**auth, "Authorization": "Bearer " + other_token, "X-Tenant-Id": "tenant-a"}
            require(request(port, path, headers=other)[0] == 403, "second tenant has independent capacity")
            status, _, _ = request(port, "/folders/events", b"", {
                "dapr-api-token": CHANNEL, "Content-Type": "application/cloudevents+json"})
            require(400 <= status < 500 and status != 429, f"empty callback ({status})")
        if host == "EventStore":
            for value in (MARKER, "corr-a"):
                connection = http.client.HTTPConnection("127.0.0.1", port, timeout=10)
                try:
                    connection.request("GET", "/alive", headers={"X-Correlation-Id": value})
                    response = connection.getresponse()
                    correlation = response.getheader("X-Correlation-Id")
                    require(correlation and MARKER not in correlation and MARKER.encode() not in response.read(4096),
                            "EventStore correlation filtering")
                    require(value == MARKER or correlation == value, "EventStore safe correlation")
                finally:
                    connection.close()
            require(slow(port, b"GET /alive HTTP/1.1\r\nHost: localhost\r\nContent-Length: 5000\r\n\r\nx"),
                    "stalled body")
            # The stalled upload consumed one ordinary permit. Each Swagger denial consumes one more.
            for expected in (401, 401, 429):
                status, _, retry = request(port, "/swagger/index.html")
                require(status == expected, "Swagger admission")
                if expected == 429:
                    require(retry and retry.isdecimal() and 1 <= int(retry) <= 60, "remaining Swagger window")
            require(request(port, "/alive")[0] == 200, "EventStore probe exemption")
        if host == "Workers":
            headers = {"dapr-api-token": CHANNEL, "Content-Type": "application/json"}
            status, body, _ = request(port, "/folders/events", b" " * 1_048_577, headers)
            require(status == 413 and b"c4_input_limit_exceeded" in body, "worker envelope")
            # A 100 Continue proves admission before the sender pauses its upload.
            with contextlib.ExitStack() as stack:
                clients = []
                for _ in range(2):
                    client = stack.enter_context(socket.create_connection(("127.0.0.1", port), timeout=8))
                    client.sendall(("POST /folders/events HTTP/1.1\r\nHost: localhost\r\n"
                                    f"dapr-api-token: {CHANNEL}\r\nContent-Length: 5000\r\n"
                                    "Content-Type: application/json\r\nExpect: 100-continue\r\n\r\n").encode())
                    require(client.recv(256).startswith(b"HTTP/1.1 100"), "worker admission")
                    clients.append(client)
                require(request(port, "/folders/events", b"{}", headers)[0] == 429, "worker concurrency")
                require(clients[0].recv(512).startswith(b"HTTP/1.1 408"), "worker deadline")
        if host == "UI":
            auth = {"Authorization": "Bearer hermetic-test-token"}
            payload = '<script>alert(1)</script>?a={{7*7}}'
            encoded = urllib.parse.quote(payload, safe="")
            status, page, _ = request(port, "/_admin/incident-stream?folder=" + encoded, headers=auth)
            require(status == 200 and payload.encode() not in page and encoded.encode() in page, "inert folder link")
            status, redacted_page, _ = request(
                port, "/_admin/incident-stream?folder=" + urllib.parse.quote(MARKER, safe=""), headers=auth)
            require(status == 200 and b'data-fc-disclosure="redacted"' in redacted_page
                    and MARKER.encode() not in redacted_page, "redacted folder query")
            for size in (65_536, 65_537):
                status, body, _ = request(port, "/folders", b" " * size, auth)
                require((status == 413) == (size > 65_536), "UI body ceiling")
            status, body, retry = request(port, "/folders", headers=auth)
            require(status == 429 and retry and b"provider_rate_limited" in body, "UI quota")
            require(request(port, "/alive")[0] == 200, "probe exemption")

        if host == "UI":
            with running(host, issuer, Folders__Ingress__PermitLimit="30", Folders__Ingress__ConcurrencyLimit="1",
                         Folders__Ingress__InteractiveConcurrencyLimit="1", Folders__Ingress__TimeoutSeconds="2") as ui:
                status, body, _ = request(ui, "/_blazor/negotiate?negotiateVersion=1", b"", auth)
                require(status == 200, "Blazor negotiation")
                path = "/_blazor?id=" + json.loads(body)["connectionToken"]
                require(request(ui, path, headers=auth)[0] == 200, "Blazor initial poll")
                poll = http.client.HTTPConnection("127.0.0.1", ui, timeout=3)
                try:
                    poll.request("GET", path, headers=auth)
                    try:
                        poll.getresponse()
                    except TimeoutError:
                        pass  # The poll outlived the ordinary two-second request timeout.
                    else:
                        raise RuntimeError("Blazor poll ended before its transport deadline")
                    require(request(ui, "/_blazor?id=unused", headers=auth)[0] == 429, "interactive saturation")
                    require(request(ui, "/folders", headers=auth)[0] == 200, "HTTP during interactive saturation")
                finally:
                    poll.close()

        print(host, "loopback checks passed", flush=True)


def backend_checks(env):
    """Use a real HTTP connection for quota responses and aborts in the command transports."""
    uploading = threading.Event()
    pending = threading.Event()
    disconnected = threading.Event()
    dispatched = threading.Event()
    timed_out = threading.Event()

    class Backend(http.server.BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_POST(self):
            if "/files/" in self.path:
                uploading.set()
            self.connection.settimeout(40)
            self.rfile.read(int(self.headers["Content-Length"]))
            dispatched.set()
            if self.headers.get("Idempotency-Key") == "key-large":
                self.send_response(202)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", "1048577")
                self.end_headers()
                with contextlib.suppress(ConnectionError):
                    self.wfile.write(MARKER.encode().ljust(1_048_577, b"x"))
                return
            if not self.connection.recv(1):
                timed_out.set()

        def do_GET(self):
            if "cancelled" in self.path:
                self.connection.settimeout(15)
                pending.set()
                if not self.connection.recv(1):
                    disconnected.set()
                return
            self.send_response(429)
            self.send_header("Content-Type", "application/problem+json")
            self.send_header("Retry-After", "7")
            self.end_headers()
            self.wfile.write(MARKER.encode())

    with http.server.ThreadingHTTPServer(("127.0.0.1", 0), Backend) as server:
        thread = threading.Thread(target=server.serve_forever)
        thread.start()
        env = dict(env, HEXALITH_FOLDERS_BASE_ADDRESS=f"http://127.0.0.1:{server.server_port}")
        cli = command("Cli") + ["folder", "status", "--folder-id"]
        try:
            result = subprocess.run(cli + ["folder-a"], env=env, timeout=15, capture_output=True)
            require(result.returncode == 70 and b"provider_rate_limited" in result.stderr
                    and MARKER.encode() not in result.stderr + result.stdout, "CLI backend 429")
            with subprocess.Popen(cli + ["cancelled"], env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE) as process:
                try:
                    require(pending.wait(8), "CLI backend started")
                    process.send_signal(signal.SIGINT)
                    stdout, stderr = process.communicate(timeout=10)
                    require(process.returncode == 1 and b"query_timeout" in stderr and disconnected.wait(4),
                            "CLI backend cancellation")
                finally:
                    if process.poll() is None:
                        process.kill()
            upload = command("Cli") + [
                "file", "add", "--expected-file-version", "0", "--expected-lock-fence", "1",
                "--folder-id", "folder_1", "--workspace-id", "workspace_1",
                "--operation-id", "01ARZ3NDEKTSV4RRFFQ69G5FAV", "--file", "-",
                "--path", "docs/item.md", "--display-name", "item.md", "--media-type", "text/plain",
                "--task-id", "task-a", "--idempotency-key", "key-file"]
            mutation = command("Cli") + ["folder", "create", "--task-id", "task-a", "--request", "-", "--idempotency-key"]
            payload = b'{"requestSchemaVersion":"v2","folderMetadata":{"displayName":"item"}}'
            # Keep stdin open and silent concurrently with the independent mutation deadline.
            with subprocess.Popen(upload, env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  stderr=subprocess.PIPE) as stalled:
                try:
                    result = subprocess.run(mutation + ["key-a"], input=payload, env=env, timeout=40, capture_output=True)
                    require(stalled.wait(timeout=10) == 1 and not uploading.is_set()
                            and b"query_timeout" in stalled.stderr.read(), "CLI stalled file input before dispatch")
                finally:
                    if stalled.poll() is None:
                        stalled.kill()
            require(dispatched.is_set() and timed_out.wait(4) and result.returncode == 71
                    and b"unknown_provider_outcome" in result.stderr and b"retryable: false" in result.stderr,
                    f"CLI dispatched mutation deadline ({result.returncode})")
            dispatched.clear()
            with subprocess.Popen(mutation + ["key-cancel"], env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  stderr=subprocess.PIPE) as process:
                try:
                    process.stdin.write(payload)
                    process.stdin.close()
                    require(dispatched.wait(10), "CLI mutation dispatched")
                    process.send_signal(signal.SIGINT)
                    require(process.wait(timeout=10) == 71 and b"unknown_provider_outcome" in process.stderr.read(),
                            "CLI cancellation after dispatch")
                finally:
                    if process.poll() is None:
                        process.kill()
            dispatched.clear()
            result = subprocess.run(mutation + ["key-large"], input=payload, env=env, timeout=15, capture_output=True)
            require(dispatched.is_set() and result.returncode == 71 and b"unknown_provider_outcome" in result.stderr
                    and MARKER.encode() not in result.stderr + result.stdout, "CLI oversized acknowledgement")
            dispatched.clear()
            with subprocess.Popen(command("Mcp"), env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  stderr=subprocess.DEVNULL) as process:
                messages = queue.Queue()

                def receive():
                    for line in process.stdout:
                        messages.put(json.loads(line))

                reader = threading.Thread(target=receive)
                reader.start()
                try:
                    def send(message):
                        process.stdin.write(json.dumps({"jsonrpc": "2.0", **message}).encode() + b"\n")
                        process.stdin.flush()

                    send({"id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18",
                          "capabilities": {}, "clientInfo": {"name": "gate", "version": "1"}}})
                    require("result" in messages.get(timeout=10), "MCP handshake")
                    send({"method": "notifications/initialized"})
                    send({"id": 2, "method": "tools/call", "params": {"name": "get-folder-lifecycle-status",
                          "arguments": {"folderId": "folder-a"}}})
                    message = messages.get(timeout=10)
                    text = message["result"]["content"][0]["text"]
                    failure = json.loads(text)
                    require(failure["code"] == "provider_rate_limited" and failure["retryable"]
                            and failure["retryAfterSeconds"] == 7 and MARKER not in text, "MCP backend 429")
                    send({"id": 3, "method": "tools/call", "params": {"name": "create-folder",
                          "arguments": {"idempotencyKey": "key-large", "taskId": "task-a", "requestJson": payload.decode()}}})
                    text = messages.get(timeout=10)["result"]["content"][0]["text"]
                    failure = json.loads(text)
                    require(dispatched.is_set() and failure["code"] == "unknown_provider_outcome"
                            and not failure["retryable"] and MARKER not in text, "MCP oversized acknowledgement")
                finally:
                    process.stdin.close()
                    try:
                        process.wait(timeout=5)
                    except subprocess.TimeoutExpired:
                        process.kill()
                        process.wait()
                    reader.join(timeout=3)
        finally:
            server.shutdown()
            thread.join()


def stdio():
    env = dict(os.environ, HEXALITH_FOLDERS_BASE_ADDRESS="http://127.0.0.1:1", HEXALITH_TOKEN=CHANNEL)
    env.pop("HEXALITH_FOLDERS_AUTH_TOKENFILE", None)
    backend_checks(env)
    oversize = MARKER + "x" * 65_536
    cli = subprocess.run(command("Cli") + ["folder", "create", "--task-id", "task-a", "--idempotency-key",
                                         "key-a", "--request", "-"], env=env, input=oversize.encode(),
                         timeout=15, capture_output=True)
    require(cli.returncode == 69 and b"c4_input_limit_exceeded" in cli.stderr and MARKER.encode() not in cli.stderr + cli.stdout, "CLI stdin")
    mcp = subprocess.run(command("Mcp"), env=env, input=(MARKER + "x" * 1_048_576 + "\n").encode(),
                         timeout=20, capture_output=True)
    require(mcp.returncode == 69 and b"input_limit_exceeded" in mcp.stderr, "MCP frame ceiling")
    require(MARKER.encode() not in mcp.stdout + mcp.stderr, "MCP disclosure")
    print("CLI and MCP stdio checks passed", flush=True)


if __name__ == "__main__":
    # Background shell jobs can inherit SIG_IGN. Install Python's normal interrupt
    # handler so exec resets it to the default and the CLI can handle Ctrl+C.
    if signal.getsignal(signal.SIGINT) == signal.SIG_IGN:
        signal.signal(signal.SIGINT, signal.default_int_handler)
    with concurrent.futures.ThreadPoolExecutor(max_workers=5) as executor:
        futures = [executor.submit(check, host) for host in ("Server", "Workers", "UI", "EventStore")]
        futures.append(executor.submit(stdio))
        for future in futures:
            future.result()
