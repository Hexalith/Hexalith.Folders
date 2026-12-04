# Story 11.2 Task 1 manifest replay

Recorded on 2026-12-04 for deferred item L2428.

The original Task 1 evidence did not retain the Python command or a schema.
This replay checks the shape of the verified rows and resolves every listed
type path to a blob at its recorded repository pin in each of two immutable
manifest revisions. It does not claim that a
formal schema check ran in July. The later review added
`FcExpandedRowHiddenBanner`, bringing the current count to 31 type paths.

Run from the Folders root with Python and PyYAML. The replay uses only local
Git objects and does not change any checkout.

```bash
run-with-temp python3 - <<'PY'
from subprocess import check_output

import yaml

path = "_bmad-output/implementation-artifacts/11-2-platform-prerequisite-api-availability.yaml"
for label, revision, expected in (
    ("original", "8188d972b5b1c2e46d7788ed07b2cf8b2eaad873", 30),
    ("reviewed", "7e8bf3de7cb66e93b01ef1d279ed7d1a734c1675", 31),
):
    content = check_output(["git", "show", f"{revision}:{path}"], text=True)
    manifest = yaml.safe_load(content)
    if manifest["schema_version"] != 1 or manifest["story"] != "11.2":
        raise SystemExit(f"{label}: unexpected manifest identity")
    rows = [row for row in manifest["availability"] if row["status"] == "verified"]
    if len(rows) != 13 or len({row["id"] for row in rows}) != 13:
        raise SystemExit(f"{label}: expected 13 distinct verified rows")
    paths = set()
    for row in rows:
        module = row["module"]
        sha = manifest["pins"][module.lower()]["sha"]
        if row["sha"] != sha or not row["types"]:
            raise SystemExit(f"{label}: missing types or inconsistent pin for {row['id']}")
        for item in row["types"]:
            if not all(isinstance(item[key], str) and item[key].strip() for key in ("name", "namespace", "path")):
                raise SystemExit(f"{label}: incomplete type entry for {row['id']}")
            target = f"{sha}:{item['path']}"
            if check_output(["git", "-C", f"references/Hexalith.{module}", "cat-file", "-t", target], text=True).strip() != "blob":
                raise SystemExit(f"{label}: expected a source blob for {row['id']}")
            paths.add((module, target))
    if len(paths) != expected:
        raise SystemExit(f"{label}: expected {expected} distinct type paths, got {len(paths)}")
    print(f"{label}: {len(rows)} verified rows, {len(paths)} pinned type paths")
PY
```
