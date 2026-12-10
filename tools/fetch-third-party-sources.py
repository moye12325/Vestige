"""Fetch the exact native component sources distributed with the Windows ZIP."""
import hashlib
import json
from pathlib import Path
import sys
import urllib.request


def fetch(destination):
    destination = Path(destination)
    destination.mkdir(parents=True, exist_ok=True)
    manifest = Path(__file__).with_name("third-party-sources.json")
    for item in json.loads(manifest.read_text(encoding="utf-8")):
        target = destination / item["file"]
        data = target.read_bytes() if target.exists() else urllib.request.urlopen(item["url"], timeout=60).read()
        if hashlib.sha256(data).hexdigest() != item["sha256"]:
            raise ValueError("Third-party source SHA-256 mismatch: " + item["file"])
        target.write_bytes(data)
        print("Verified " + item["file"])
    (destination / manifest.name).write_bytes(manifest.read_bytes())


if __name__ == "__main__":
    fetch(sys.argv[1])
