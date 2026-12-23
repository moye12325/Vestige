"""Check current release references without rewriting historical release notes."""
from datetime import date
import os
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def read(path):
    return (ROOT / path).read_text(encoding="utf-8-sig")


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

    manual = read("docs/使用手册.md")
    header = re.findall(
        r"^文档更新：(\d{4}-\d{2}-\d{2})。当前预览文档：(\[[^\]\n]+\]\([^)\n]+\))", manual, re.MULTILINE
    )
    if len(header) != 1 or header[0][1] != f"[{version}]({notes.removeprefix('docs/')})":
        yield f"docs/使用手册.md: expected one dated release reference to {version}"
    else:
        try:
            date.fromisoformat(header[0][0])
        except ValueError:
            yield "docs/使用手册.md: invalid update date"

    # Only check current-version statements, not previous baselines or feature history.
    for path, prefix in [
        ("README.md", "**[Vestige v"),
        ("README.md", "当前预览版 `"),
        ("README.md", "| 当前预览版 |"),
        ("TODO.md", "当前预览版："),
        ("docs/第一版产品需求.md", "| 当前预览版 |"),
        ("docs/需求对齐分析.md", "当前预览版："),
    ]:
        matches = [line for line in read(path).splitlines() if line.startswith(prefix)]
        link = notes.removeprefix("docs/") if path.startswith("docs/") else notes
        required = [f"[{version}]({link})"]
        if prefix == "**[Vestige v":
            required = [f"[Vestige {version}]({link})"]
        elif prefix == "当前预览版 `":
            required = [f"`{version}`", f"/releases/tag/{version})", f"`Vestige-{version}-win-x64.zip`", f"]({link})"]
        if len(matches) != 1 or any(text not in matches[0] for text in required):
            yield f"{path}: expected one '{prefix}' statement pointing to {version} ({link})"


if __name__ == "__main__":
    errors = list(check())
    if errors:
        sys.exit("\n".join(errors))
    print("Release documentation matches docs/releases/current.txt")
