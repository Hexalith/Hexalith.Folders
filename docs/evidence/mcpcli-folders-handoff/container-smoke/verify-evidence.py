#!/usr/bin/env python3
"""Allowlist non-secret release and resource fields before retaining evidence."""

import hashlib
import json
import os
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET
import zipfile


def package():
    assets = json.loads(Path("obj/project.assets.json").read_text())
    key = "Hexalith.Folders.Aspire/" + os.environ["FoldersAspireVersion"]
    libraries = assets["libraries"]
    if {name for name in libraries if name.startswith("Hexalith.")} != {key} or any(
        item["type"] != "package" for item in libraries.values()
    ):
        sys.exit("Unexpected runtime package or project reference in the helper graph")
    library = libraries[key]
    archives = (
        archive for root in assets["packageFolders"]
        for archive in (Path(root) / library["path"]).glob("*.nupkg")
    )
    archive = next(archives, None)
    if archive is None:
        sys.exit("Restored package archive is not available")
    with zipfile.ZipFile(archive) as contents:
        root = ET.fromstring(contents.read("Hexalith.Folders.Aspire.nuspec"))
    metadata = root.find("{*}metadata")
    repository = metadata.find("{*}repository")
    release_sha = os.environ["FOLDERS_EXPECTED_RELEASE_SHA"]
    if not re.fullmatch(r"[a-f0-9]{40}", release_sha) or repository is None or repository.attrib.get("commit") != release_sha:
        sys.exit("Restored NuGet repository SHA differs from the centrally published release receipt")
    if repository.attrib.get("url") != "https://github.com/Hexalith/Hexalith.Folders":
        sys.exit("Unexpected NuGet repository")
    return {"package": key, "repositorySha": release_sha, "archiveSha256": hashlib.sha256(archive.read_bytes()).hexdigest(),
            "restoredPackageCount": len(libraries), "centralReleaseUrl": os.environ["FOLDERS_RELEASE_URL"],
            "hostedRunUrl": os.environ["FOLDERS_HOSTED_RUN_URL"]}


def describe():
    healthy = {"eventstore", "tenants", "folders"}
    names = healthy | {"folders-workers", "folders-ui"}
    fields = ("name", "displayName", "resourceType", "state", "healthStatus")
    resources = {}
    for item in json.load(sys.stdin)["resources"]:
        # Isolated Aspire launches suffix instance names, e.g. folders-abc123.
        name = item.get("displayName") or item.get("name")
        if name not in names or item.get("resourceType") != "Container":
            continue
        if name in resources or item.get("state") != "Running" or (
            name in healthy and item.get("healthStatus") != "Healthy"
        ):
            sys.exit(f"Unexpected resource count, state or health for {name}")
        resources[name] = {key: value for key, value in item.items() if key in fields}
    if resources.keys() != names:
        sys.exit("Aspire did not report all five expected application containers")
    return [resources[name] for name in sorted(resources)]


if __name__ == "__main__":
    print(json.dumps({"package": package, "describe": describe}[sys.argv[1]](), indent=2))
