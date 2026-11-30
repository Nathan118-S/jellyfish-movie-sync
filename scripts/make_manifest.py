#!/usr/bin/env python3
"""Writes a Jellyfin plugin-repository manifest.json to stdout.

stdin: one line per build, "version|targetAbi|sourceUrl|md5".
args:  path to build.yaml (for name/guid/descriptions), base URL the icon is published at.
"""
import datetime
import json
import re
import sys


def read_meta(path):
    meta, key, block = {}, None, []
    for line in open(path, encoding="utf-8"):
        if line.startswith((" ", "\t")) and key:
            block.append(line.strip())
            continue
        if key:
            meta[key] = " ".join(block).strip()
            key, block = None, []
        m = re.match(r'^(\w+):\s*(.*)$', line.rstrip("\n"))
        if not m:
            continue
        k, v = m.group(1), m.group(2).strip()
        if v in (">", "|"):
            key = k
        else:
            meta[k] = v.strip('"')
    if key:
        meta[key] = " ".join(block).strip()
    return meta


meta = read_meta(sys.argv[1])
base_url = sys.argv[2].rstrip("/")
now = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")

versions = []
for line in sys.stdin:
    line = line.strip()
    if not line:
        continue
    version, abi, url, md5 = line.split("|")
    versions.append({
        "version": version,
        "changelog": meta.get("changelog", ""),
        "targetAbi": abi,
        "sourceUrl": url,
        "checksum": md5,
        "timestamp": now,
    })

# Newest first; Jellyfin installs the highest version whose targetAbi the server satisfies.
versions.sort(key=lambda v: [int(p) for p in v["version"].split(".")], reverse=True)

json.dump([{
    "guid": meta["guid"],
    "name": meta["name"],
    "description": meta.get("description", ""),
    "overview": meta.get("overview", ""),
    "owner": meta.get("owner", ""),
    "category": meta.get("category", "General"),
    "imageUrl": base_url + "/icon.png",
    "versions": versions,
}], sys.stdout, indent=2)
sys.stdout.write("\n")
