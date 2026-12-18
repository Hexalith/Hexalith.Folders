"""Run under run-with-temp with a built CLI test assembly and a local Python image."""

import os
from pathlib import Path
import stat
import subprocess
import sys
import tempfile


PROBE = """
import os
import sys

uid, gid, inode = map(int, sys.argv[1:])
assert os.geteuid() == uid and os.getegid() == gid
info = os.stat('credential')
assert info.st_ino == inode and info.st_uid != uid
assert info.st_gid == gid or info.st_gid not in os.getgroups()
for mode in (os.O_RDONLY, os.O_WRONLY):
    os.close(os.open('control', mode))
    try:
        fd = os.open('credential', mode)
    except PermissionError:
        continue
    os.close(fd)
    raise SystemExit(1)
"""


def main(assembly: str) -> None:
    with tempfile.TemporaryDirectory(dir=os.environ["TMPDIR"]) as scratch:
        directory = Path(scratch)
        directory.chmod(0o755)
        credential = directory / "credential"
        control = directory / "control"
        control.touch()
        control.chmod(0o666)
        subprocess.run(
            ["dotnet", assembly, "-noLogo", "-noColor", "-method",
             "Hexalith.Folders.Cli.Tests.CredentialFilePermissionsTests.ChildProcessUmaskWriteProbe"],
            env={**os.environ, "HEXALITH_TEST_UMASK_WRITE_TARGET": str(credential),
                 "HEXALITH_TEST_UMASK_WRITE_PAYLOAD": "synthetic"},
            capture_output=True, timeout=60, check=True,
        )
        info = credential.stat()
        if stat.S_IMODE(info.st_mode) != 0o600 or credential.read_bytes() != b"synthetic":
            raise RuntimeError("Owner probe failed")
        for role, uid, gid in [("group", 65533, info.st_gid), ("world", 65534, 65534)]:
            if role == "world" and gid == info.st_gid:
                raise RuntimeError("World identity must be outside the owner group")
            subprocess.run(
                ["docker", "run", "--rm", "--pull=never", "--network=none", "--cap-drop=ALL",
                 "--security-opt=no-new-privileges", "--user", f"{uid}:{gid}",
                 "--mount", f"type=bind,src={directory},dst=/probe", "-w", "/probe",
                 "python:3.12.13-slim-bookworm", "python3", "-I", "-c", PROBE,
                 str(uid), str(gid), str(info.st_ino)],
                capture_output=True, timeout=60, check=True,
            )
            print(f"{role} control readable and writable, credential read and write denied")


if __name__ == "__main__":
    try:
        main(sys.argv[1])
    except Exception:
        sys.exit("Independent credential access verification failed")
