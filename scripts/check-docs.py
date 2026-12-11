"""Check active public documentation links, anchors, bilingual parity, and baseline identity."""
import json
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
SKIP_DIRS = {"node_modules", "bin", "obj", "artifacts", ".git"}
ARCHIVE_PREFIX = "docs/archive/"
REPO_BLOB_PREFIX = "https://github.com/gentt1024/Cordis.NET/blob/main/"

PACKAGES = [
    "src/Cordis.Core",
    "src/Cordis.Scope",
    "src/Cordis.Services",
    "src/Cordis.Configuration",
    "src/Cordis.Loader",
    "src/Cordis.Clr.Abstractions",
    "src/Cordis.Remote.Abstractions",
    "src/Cordis.Profiles",
    "src/Cordis.Remote",
    "src/Cordis.Remote.Loader",
    "src/Cordis.ClientModules",
    "src/Cordis.Management",
    "src/Cordis.Clr",
    "src/Cordis.Clr.Toolchain",
    "src/Cordis.Hosting",
    "src/Cordis.AspNetCore",
    "src/Cordis.AspNetCore.Management",
    "src/Cordis.JavaScript",
    "tools/Cordis.Clr.Build",
    "tools/Cordis.Typert.Build",
    "tools/Cordis.Cli",
    "examples/Greeting.Plugin",
]

LINK = re.compile(r"(?<!!)\[([^\]]*)\]\(([^)]+)\)")
FENCE = re.compile(r"^```[^\n]*\n(.*?)^```\s*$", re.MULTILINE | re.DOTALL)
HEADING = re.compile(r"^(#+)\s+(.+?)\s*$", re.MULTILINE)
HTML_ANCHOR = re.compile(r'<a\s+id="([^"]+)"')
INTENTIONAL_LANG_MARKER = re.compile(r"(English|Chinese|英文|中文)", re.IGNORECASE)


def fail(message: str) -> None:
    print(f"documentation check: {message}", file=sys.stderr)
    raise SystemExit(1)


def read_text(path: Path) -> str:
    if not path.is_file():
        fail(f"missing {path.relative_to(ROOT).as_posix()}")
    return path.read_text(encoding="utf-8-sig")


def is_skipped(path: Path) -> bool:
    return any(part in SKIP_DIRS for part in path.parts)


def is_archived(relative: str) -> bool:
    return relative.startswith(ARCHIVE_PREFIX)


def github_slug(heading_text: str) -> str:
    text = heading_text.strip()
    text = re.sub(r"`([^`]*)`", r"\1", text)
    text = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", text)
    text = text.lower()
    text = re.sub(r"[^\w\s-]", "", text, flags=re.UNICODE)
    text = re.sub(r" +", "-", text)
    return text


def collect_anchors(text: str) -> set[str]:
    stripped = FENCE.sub("", text)
    anchors: set[str] = set()
    counts: dict[str, int] = {}
    for match in HEADING.finditer(stripped):
        slug = github_slug(match.group(2))
        if slug in counts:
            counts[slug] += 1
            anchors.add(f"{slug}-{counts[slug]}")
        else:
            counts[slug] = 0
            anchors.add(slug)
    for match in HTML_ANCHOR.finditer(stripped):
        anchors.add(match.group(1))
    return anchors


def strip_fences_preserve_lines(text: str) -> str:
    def replacer(match: re.Match[str]) -> str:
        return "\n" * match.group(0).count("\n")
    return FENCE.sub(replacer, text)


def discover_active_docs() -> list[Path]:
    docs: list[Path] = []
    for path in sorted(ROOT.rglob("*.md")):
        if is_skipped(path):
            continue
        relative = path.relative_to(ROOT).as_posix()
        if is_archived(relative):
            continue
        docs.append(path)
    return docs


def discover_bilingual_pairs(active_docs: list[Path]) -> list[tuple[str, str]]:
    rel_set = {path.relative_to(ROOT).as_posix() for path in active_docs}
    pairs: list[tuple[str, str]] = []
    for rel in sorted(rel_set):
        if rel.endswith(".zh.md"):
            english = rel[:-6] + ".md"
            if english not in rel_set:
                fail(f"{rel} has no English counterpart {english}")
            pairs.append((english, rel))
    return pairs


def resolve_repo_target(source: Path, target: str) -> Path | None:
    if target.startswith(REPO_BLOB_PREFIX):
        return (ROOT / target[len(REPO_BLOB_PREFIX):]).resolve()
    if re.match(r"^[a-z][a-z0-9+.-]*:", target, re.I):
        return None
    return (source.parent / target).resolve()


def main() -> None:
    active_docs = discover_active_docs()
    pairs = discover_bilingual_pairs(active_docs)
    anchor_cache: dict[Path, set[str]] = {}

    def anchors_for(path: Path) -> set[str]:
        if path not in anchor_cache:
            anchor_cache[path] = collect_anchors(read_text(path))
        return anchor_cache[path]

    # 1. Bilingual pair structural parity (language switch, heading levels, code blocks)
    for english, chinese in pairs:
        left, right = read_text(ROOT / english), read_text(ROOT / chinese)
        for rel, text, peer in ((english, left, Path(chinese).name), (chinese, right, Path(english).name)):
            non_empty = [line for line in text.splitlines() if line.strip()]
            if len(non_empty) < 2 or not non_empty[0].startswith("# ") or peer not in non_empty[1]:
                fail(f"{rel} must place its language switch directly after H1")
        if [len(m.group(1)) for m in HEADING.finditer(FENCE.sub("", left))] != [
            len(m.group(1)) for m in HEADING.finditer(FENCE.sub("", right))
        ]:
            fail(f"heading structure differs: {english} / {chinese}")
        if FENCE.findall(left) != FENCE.findall(right):
            fail(f"code blocks differ: {english} / {chinese}")

    # 2. Package README independence statements
    for directory in PACKAGES:
        en_text = read_text(ROOT / directory / "README.md")
        if "independently maintained" not in en_text:
            fail(f"{directory}/README.md lacks independence statement")
        zh_path = ROOT / directory / "README.zh.md"
        if zh_path.is_file():
            zh_text = read_text(zh_path)
            if "独立维护" not in zh_text:
                fail(f"{directory}/README.zh.md lacks independence statement")

    # 3. Mechanical baseline provenance consistency (NOTICE.md vs upstream.lock.json)
    lock_data = json.loads(read_text(ROOT / "upstream.lock.json"))
    locked_commit = lock_data["harness"]["commit"]
    notice_text = read_text(ROOT / "NOTICE.md")
    if locked_commit not in notice_text:
        fail(f"NOTICE.md must reference locked upstream commit {locked_commit} from upstream.lock.json")

    # 4. Active link targets, heading anchors, and accidental wrong-language cross-links
    for path in active_docs:
        relative = path.relative_to(ROOT).as_posix()
        is_zh = relative.endswith(".zh.md")
        raw_text = read_text(path)
        stripped = strip_fences_preserve_lines(raw_text)
        non_empty_lines_seen = 0

        for lineno, line in enumerate(stripped.splitlines(), 1):
            if line.strip():
                non_empty_lines_seen += 1
            is_switch_line = non_empty_lines_seen == 2

            for match in LINK.finditer(line):
                label = match.group(1).strip()
                raw_target = match.group(2).strip().split(maxsplit=1)[0].strip("<>")
                if not raw_target:
                    continue
                target_path_part, _, fragment = raw_target.partition("#")

                if not target_path_part:
                    resolved = path.resolve()
                else:
                    resolved = resolve_repo_target(path, target_path_part)
                    if resolved is None:
                        continue
                    try:
                        resolved.relative_to(ROOT)
                    except ValueError:
                        fail(f"{relative}:{lineno}: link escapes repository: {raw_target}")
                    if not resolved.exists():
                        fail(f"{relative}:{lineno}: missing link target: {raw_target}")

                target_rel = resolved.relative_to(ROOT).as_posix()

                # Validate heading anchor when linking to an active Markdown document
                if fragment and resolved.is_file() and target_rel.endswith(".md") and not is_archived(target_rel):
                    if fragment not in anchors_for(resolved):
                        fail(f"{relative}:{lineno}: missing anchor #{fragment} in {target_rel}")

                # Catch accidental wrong-language cross-links unless intentional or archived
                if is_switch_line or is_archived(target_rel) or not target_rel.endswith(".md"):
                    continue
                if INTENTIONAL_LANG_MARKER.search(label):
                    continue
                if not is_zh and target_rel.endswith(".zh.md"):
                    fail(f"{relative}:{lineno}: English doc links to Chinese file {raw_target}")
                if is_zh and not target_rel.endswith(".zh.md"):
                    zh_twin = resolved.with_name(resolved.stem + ".zh.md")
                    if zh_twin.is_file():
                        fail(f"{relative}:{lineno}: Chinese doc links to English {raw_target} despite {zh_twin.name} existing")

    print(
        f"documentation check passed: {len(active_docs)} active docs, "
        f"{len(pairs)} bilingual pairs, {len(PACKAGES)} package readmes, "
        f"locked commit {locked_commit[:7]}"
    )


if __name__ == "__main__":
    main()
