"""Run under run-with-temp with a built CLI test assembly and a local Python image."""

import os
from pathlib import Path
import stat
import subprocess
import sys
import tempfile
import uuid


PROBE = """
import os
import stat
import sys

role = sys.argv[1]
uid, gid, inode = map(int, sys.argv[2:])
assert os.geteuid() == uid and os.getegid() == gid
info = os.lstat('credential')
assert stat.S_ISREG(info.st_mode)
assert info.st_ino == inode and info.st_uid != uid
if role == "group":
    assert info.st_gid == gid
else:
    assert role == "world" and info.st_gid != gid and info.st_gid not in os.getgroups()
for mode in (os.O_RDONLY, os.O_WRONLY):
    os.close(os.open('control', mode))
    try:
        fd = os.open('credential', mode)
    except PermissionError:
        continue
    os.close(fd)
    raise SystemExit(1)
"""


DEFAULT_IMAGE = "python@sha256:4766d8b510c428e595d74b9cc5bbb2fae8e26316fffb4adc89908d79aacd58a2"
stage = "arguments"


def main() -> None:
    global stage
    if len(sys.argv) != 2 or not Path(sys.argv[1]).is_file():
        raise ValueError
    assembly = sys.argv[1]
    stage = "workspace"
    root = os.environ.get("TMPDIR", "")
    if not root.strip() or "," in root:
        raise ValueError
    root = Path(root).resolve(strict=True)
    if "," in str(root) or not root.is_dir():
        raise ValueError
    image = os.environ.get("HEXALITH_VERIFY_PYTHON_IMAGE") or DEFAULT_IMAGE
    with tempfile.TemporaryDirectory(dir=root) as scratch:
        directory = Path(scratch)
        directory.chmod(0o755)
        credential = directory / "credential"
        control = directory / "control"
        control.touch()
        control.chmod(0o666)
        stage = "writer"
        subprocess.run(
            ["dotnet", assembly, "-noLogo", "-noColor", "-method",
             "Hexalith.Folders.Cli.Tests.CredentialFilePermissionsTests.ChildProcessUmaskWriteProbe"],
            env={**os.environ, "HEXALITH_TEST_UMASK_WRITE_TARGET": str(credential),
                 "HEXALITH_TEST_UMASK_WRITE_PAYLOAD": "synthetic"},
            umask=0o000, capture_output=True, timeout=60, check=True,
        )
        stage = "owner"
        info = credential.lstat()
        if not stat.S_ISREG(info.st_mode) or info.st_uid != os.geteuid() or info.st_uid in (65533, 65534):
            raise RuntimeError
        if stat.S_IMODE(info.st_mode) != 0o600 or credential.read_bytes() != b"synthetic":
            raise RuntimeError("Owner probe failed")
        for role, uid, gid in [("group", 65533, info.st_gid), ("world", 65534, 65534)]:
            if role == "world" and gid == info.st_gid:
                raise RuntimeError("World identity must be outside the owner group")
            stage = role
            name = f"credential-{uuid.uuid4().hex}"
            try:
                subprocess.run(
                    ["docker", "run", "--name", name, "--rm", "--pull=never", "--network=none", "--cap-drop=ALL",
                     "--security-opt=no-new-privileges", "--user", f"{uid}:{gid}",
                     "--mount", f"type=bind,src={directory},dst=/probe", "-w", "/probe",
                     image, "python3", "-I", "-c", PROBE, role, str(uid), str(gid), str(info.st_ino)],
                    capture_output=True, timeout=60, check=True,
                )
            except subprocess.TimeoutExpired:
                stage = "cleanup"
                subprocess.run(["docker", "rm", "-f", name], capture_output=True, timeout=30, check=True)
                stage = role
                raise
            print(f"{role} control readable and writable, credential read and write denied")


if __name__ == "__main__":
    try:
        main()
    except Exception:
        sys.exit(f"Independent credential access verification failed ({stage})")
