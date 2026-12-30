"""Exercise the release gate without editing the checkout or creating a tag."""
import os
from pathlib import Path
import re
import runpy
import unittest
from unittest.mock import patch


class ReleaseDocumentationTests(unittest.TestCase):
    def setUp(self):
        checker = runpy.run_path(str(Path(__file__).with_name("check-release-docs.py")))
        self.check = checker["check"]
        self.read = checker["read"]
        self.version = self.read("docs/releases/current.txt").strip()

    def test_current_checkout_and_tag(self):
        with patch.dict(os.environ, GITHUB_REF_TYPE="tag", GITHUB_REF_NAME=self.version):
            self.assertEqual([], list(self.check()))
        with patch.dict(os.environ, GITHUB_REF_TYPE="tag", GITHUB_REF_NAME="v0.0.0-wrong"):
            self.assertTrue(any("does not match" in error for error in self.check()))

    def test_bilingual_downloads_reject_stale_links_and_wrong_assets(self):
        asset = f"Vestige-{self.version}-win-x64.zip"
        for path in ("README.md", "README.en.md", "docs/quick-start.en.md"):
            text = self.read(path)
            for target in (f"/tag/{self.version}", f"/download/{self.version}/{asset}",
                           f"/download/{self.version}/{asset}.sha256", f"releases/{self.version}.md"):
                with self.subTest(path=path, target=target):
                    self.assertIn(target, text)
                    wrong = text.replace(target, target.replace(self.version, "v0.0.0-stale"))
                    with patch.dict(self.check.__globals__, read=lambda name: wrong if name == path else self.read(name)):
                        self.assertTrue(any(error.startswith(path + ":") for error in self.check()))

    def test_site_rejects_a_single_outdated_download_label_or_command(self):
        filename = f"Vestige-{self.version}-win-x64.zip"
        archive = f"/download/{self.version}/{filename}"
        for path in ("site/index.html", "site/en.html"):
            text = self.read(path)
            for case, target, occurrence in [
                ("first download", archive + '"', 0),
                ("second download", archive + '"', 1),
                ("release link", f"/tag/{self.version}", 0),
                ("version label", f">{self.version} ", 0),
                ("checksum", archive + '.sha256"', 0),
                ("hash command", f"Get-FileHash .\\{filename}", 0),
                ("read command", f"Get-Content .\\{filename}.sha256", 0),
            ]:
                with self.subTest(path=path, case=case):
                    hits = list(re.finditer(re.escape(target), text))
                    self.assertGreater(len(hits), occurrence)
                    hit = hits[occurrence]
                    wrong = text[:hit.start()] + target.replace(self.version, "v0.0.0-stale") + text[hit.end():]
                    with patch.dict(self.check.__globals__, read=lambda name: wrong if name == path else self.read(name)):
                        self.assertTrue(any(error.startswith(path + ":") for error in self.check()))

    def test_site_checks_the_first_pre_used_by_the_copy_button(self):
        for path in ("site/index.html", "site/en.html"):
            text = self.read(path)
            wrong = text.replace("<pre>", "<pre>Get-Content stale.zip.sha256</pre><pre>", 1)
            with self.subTest(path=path), patch.dict(
                self.check.__globals__, read=lambda name: wrong if name == path else self.read(name)
            ):
                self.assertTrue(any(error.startswith(path + ":") for error in self.check()))

    def test_dated_headers_reject_drift_even_when_all_other_references_match(self):
        for path in ("README.md", "docs/使用手册.md"):
            text = self.read(path)
            header = next(line for line in text.splitlines() if line.startswith("文档更新："))
            for case, replacement in {
                "missing": "",
                "invalid date": re.sub(r"\d{4}-\d{2}-\d{2}", "2026-02-30", header),
                "stale version": header.replace(self.version, "v0.0.0-stale", 1),
                "wrong link": header.replace(self.version + ".md", "wrong.md"),
                "duplicate": header + "\n" + header,
            }.items():
                def read(candidate):
                    return text.replace(header, replacement) if candidate == path else self.read(candidate)

                with self.subTest(path=path, case=case), patch.dict(self.check.__globals__, read=read):
                    self.assertTrue(any(error.startswith(path + ":") for error in self.check()))


if __name__ == "__main__":
    unittest.main()
