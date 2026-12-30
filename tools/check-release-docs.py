"""Check current release references without rewriting historical release notes."""
from datetime import date
from html.parser import HTMLParser
import os
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def read(path):
    return (ROOT / path).read_text(encoding="utf-8-sig")


class ReleasePage(HTMLParser):
    """Read the download controls and the first pre copied by site/site.js."""

    def __init__(self):
        super().__init__()
        self.links = {"download": [], "hash": [], "version": []}
        self.label = ""
        self.commands = None
        self.in_label = self.in_commands = False

    def handle_starttag(self, tag, attrs):
        if tag == "a":
            attrs = dict(attrs)
            classes = (attrs.get("class") or "").split()
            for role, links in self.links.items():
                if role in classes:
                    links.append(attrs.get("href"))
            self.in_label = "version" in classes
        elif tag == "pre" and self.commands is None:
            self.commands = ""
            self.in_commands = True

    def handle_endtag(self, tag):
        if tag == "a":
            self.in_label = False
        elif tag == "pre":
            self.in_commands = False

    def handle_data(self, data):
        if self.in_label:
            self.label += data
        if self.in_commands:
            self.commands += data


def check_site(version, releases, archive):
    filename = archive.rsplit("/", 1)[1]
    commands = [
        f"Get-FileHash .\\{filename} -Algorithm SHA256 | Select-Object -ExpandProperty Hash",
        f"Get-Content .\\{filename}.sha256",
    ]
    for path in ("site/index.html", "site/en.html"):
        page = ReleasePage()
        page.feed(read(path))
        page.close()
        for role, targets in (
            ("download", [archive, archive]),
            ("hash", [archive + ".sha256"]),
            ("version", [f"{releases}/tag/{version}"]),
        ):
            if page.links[role] != targets:
                yield f"{path}: expected {len(targets)} {role} link(s) to {targets[0]}"
        if page.label.split()[:1] != [version]:
            yield f"{path}: expected a release label matching {version}"
        if (page.commands or "").strip().splitlines() != commands:
            yield f"{path}: expected the copy button to select SHA256 commands for {filename}"


def check():
    version = read("docs/releases/current.txt").strip()
    if not re.fullmatch(r"v\d+\.\d+\.\d+(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?", version):
        yield "Invalid release tag in docs/releases/current.txt"
        return
    if os.getenv("GITHUB_REF_TYPE") == "tag" and os.getenv("GITHUB_REF_NAME") != version:
        yield f"Tag {os.getenv('GITHUB_REF_NAME')} does not match docs/releases/current.txt ({version})"

    notes = f"docs/releases/{version}.md"
    if not (ROOT / notes).is_file() or read(notes).split("\n", 1)[0].strip() != f"# Vestige {version}":
        yield f"Missing release notes or incorrect heading: {notes}"

    for path, label, link in [
        ("README.md", "当前预览版：", notes),
        ("docs/使用手册.md", "当前预览文档：", notes.removeprefix("docs/")),
    ]:
        headers = [line for line in read(path).splitlines() if line.startswith("文档更新：")]
        if len(headers) != 1:
            yield f"{path}: expected one dated release reference to {version}"
            continue
        header = re.match(r"^文档更新：(\d{4}-\d{2}-\d{2})。(.*)$", headers[0])
        if not header or not header[2].startswith(f"{label}[{version}]({link})"):
            yield f"{path}: expected dated release reference to {version} ({link})"
            continue
        try:
            date.fromisoformat(header[1])
        except ValueError:
            yield f"{path}: invalid update date"

    # All entry points must link to the actual portable build, checksum and release notes.
    releases = "https://github.com/moye12325/Vestige/releases"
    archive = f"{releases}/download/{version}/Vestige-{version}-win-x64.zip"
    yield from check_site(version, releases, archive)
    for path in ("README.md", "README.en.md", "docs/quick-start.en.md"):
        text = read(path)
        local_notes = notes.removeprefix("docs/") if path.startswith("docs/") else notes
        for target in (archive, archive + ".sha256", f"{releases}/tag/{version}", local_notes):
            if f"]({target})" not in text:
                yield f"{path}: missing release link to {target}"
        if f"[{version}]({releases}/tag/{version})" not in text:
            yield f"{path}: expected a release label matching {version}"
        for reference in re.findall(r"(?:/releases/(?:download|tag)/|Vestige-)(v[0-9.]+(?:-[\w.]+)?)", text):
            if reference != version:
                yield f"{path}: stale version {reference} (expected {version})"

    # Only check current-version statements, not previous baselines or feature history.
    for path, prefix in [
        ("TODO.md", "当前预览版："),
        ("docs/第一版产品需求.md", "| 当前预览版 |"),
        ("docs/需求对齐分析.md", "当前预览版："),
    ]:
        matches = [line for line in read(path).splitlines() if line.startswith(prefix)]
        link = notes.removeprefix("docs/") if path.startswith("docs/") else notes
        if len(matches) != 1 or f"[{version}]({link})" not in matches[0]:
            yield f"{path}: expected one '{prefix}' statement pointing to {version} ({link})"


if __name__ == "__main__":
    errors = list(check())
    if errors:
        sys.exit("\n".join(errors))
    print("Release documentation matches docs/releases/current.txt")
