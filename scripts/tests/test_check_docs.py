import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

SCRIPT_PATH = Path(__file__).resolve().parents[1] / "check-docs.py"


def load_module():
    spec = importlib.util.spec_from_file_location("check_docs_module", SCRIPT_PATH)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class CheckDocsTests(unittest.TestCase):
    def make_repo(self, root: Path, commit: str = "9c2670d3bce5275e0d1610272958121af87787bb") -> None:
        (root / "upstream.lock.json").write_text(
            json.dumps({"harness": {"commit": commit}}), encoding="utf-8"
        )
        (root / "NOTICE.md").write_text(f"# Notice\n\nTargets `{commit}`.\n", encoding="utf-8")
        (root / "README.md").write_text(
            "# Demo\n\nEnglish | [中文](README.zh.md)\n\n## Section One\n\nSee [Guide](docs/guide.md#details).\n",
            encoding="utf-8",
        )
        (root / "README.zh.md").write_text(
            "# 示例\n\n[English](README.md) | 中文\n\n## 第一节\n\n见[指南](docs/guide.zh.md#详情)与[归档（英文）](docs/archive/old.md)。\n",
            encoding="utf-8",
        )
        (root / "docs").mkdir(parents=True, exist_ok=True)
        (root / "docs/guide.md").write_text(
            "# Guide\n\nEnglish | [中文](guide.zh.md)\n\n## Details\n\nBody.\n",
            encoding="utf-8",
        )
        (root / "docs/guide.zh.md").write_text(
            "# 指南\n\n[English](guide.md) | 中文\n\n## 详情\n\n正文。\n",
            encoding="utf-8",
        )
        (root / "docs/archive").mkdir(parents=True, exist_ok=True)
        (root / "docs/archive/old.md").write_text(
            "# Old\n\nBroken historical link [x](missing.md) is ignored in archive.\n",
            encoding="utf-8",
        )
        mod = load_module()
        for pkg in mod.PACKAGES:
            pkg_dir = root / pkg
            pkg_dir.mkdir(parents=True, exist_ok=True)
            (pkg_dir / "README.md").write_text(
                f"# {pkg}\n\nCordis.NET is independently maintained.\n", encoding="utf-8"
            )

    def run_check(self, root: Path):
        mod = load_module()
        mod.ROOT = root.resolve()
        mod.main()

    def test_valid_repo_passes_and_ignores_archive_links(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.make_repo(root)
            self.run_check(root)

    def test_missing_anchor_fails(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.make_repo(root)
            (root / "README.md").write_text(
                "# Demo\n\nEnglish | [中文](README.zh.md)\n\n## Section One\n\nSee [Guide](docs/guide.md#nope).\n",
                encoding="utf-8",
            )
            with self.assertRaises(SystemExit):
                self.run_check(root)

    def test_accidental_wrong_language_link_fails_while_explicit_marker_passes(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.make_repo(root)
            (root / "README.zh.md").write_text(
                "# 示例\n\n[English](README.md) | 中文\n\n## 第一节\n\n见[指南](docs/guide.md#details)。\n",
                encoding="utf-8",
            )
            with self.assertRaises(SystemExit):
                self.run_check(root)

            (root / "README.zh.md").write_text(
                "# 示例\n\n[English](README.md) | 中文\n\n## 第一节\n\n见[指南（英文）](docs/guide.md#details)。\n",
                encoding="utf-8",
            )
            self.run_check(root)

    def test_notice_commit_mismatch_fails(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.make_repo(root)
            (root / "NOTICE.md").write_text("# Notice\n\nTargets `687f282`.\n", encoding="utf-8")
            with self.assertRaises(SystemExit):
                self.run_check(root)


if __name__ == "__main__":
    unittest.main()
