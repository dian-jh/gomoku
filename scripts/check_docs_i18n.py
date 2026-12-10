#!/usr/bin/env python3
"""Mechanical quality gate for bilingual documentation and Markdown integrity.

Checks enforced (any violation exits with code 1):
1. Trio completeness: wherever *.zh.md or *.i18n.yaml exists, all three files
   (<name>.md, <name>.zh.md, <name>.i18n.yaml) must exist and match metadata.
   Root AGENTS.md / CLAUDE.md must remain single-language.
2. Strict heading alignment: ATX headings in <name>.md and <name>.zh.md
   (ignoring fenced code blocks) must match sections in <name>.i18n.yaml
   in exact count, order, heading level, and heading text.
3. Relative link & anchor validity: every internal relative link and heading
   anchor across all Markdown files must resolve to an existing file/anchor.
4. AGENTS.md conciseness: root AGENTS.md must stay <= 150 lines and <= 1600 words.
"""

from __future__ import annotations

import argparse
import re
import sys
import unicodedata
from dataclasses import dataclass
from pathlib import Path
from urllib.parse import unquote

MAX_AGENTS_LINES = 150
MAX_AGENTS_WORDS = 1600

IGNORED_DIR_NAMES = {
    ".git",
    ".vs",
    ".idea",
    "bin",
    "obj",
    "node_modules",
    "TestResults",
    "coverage",
    "build",
}

EXTERNAL_SCHEMES = (
    "http://",
    "https://",
    "mailto:",
    "tel:",
    "data:",
    "javascript:",
    "file://",
)

FENCE_OPEN_RE = re.compile(r"^ {0,3}(`{3,}|~{3,})")
ATX_HEADING_RE = re.compile(r"^ {0,3}(#{1,6})[ \t]+(.+?)(?:[ \t]+#+[ \t]*)?$")
LINK_RE = re.compile(r"!?\[[^\]]*\]\(([^)]+)\)")
INLINE_CODE_RE = re.compile(r"(`+)(.+?)\1")
GITHUB_LINE_ANCHOR_RE = re.compile(r"^L\d+(?:-L\d+)?$", re.IGNORECASE)


@dataclass(frozen=True)
class Heading:
    line: int
    level: int
    text: str


@dataclass(frozen=True)
class SectionSpec:
    key: str
    level: int
    en: str
    zh: str


@dataclass(frozen=True)
class I18nManifest:
    en: str
    zh: str
    sections: list[SectionSpec]


def is_ignored_path(rel_path: Path) -> bool:
    for part in rel_path.parts[:-1]:
        if part in IGNORED_DIR_NAMES or part.startswith("build-"):
            return True
    return False


def is_claude_pointer(repo_root: Path, md_path: Path) -> bool:
    if md_path.parent != repo_root or md_path.name != "CLAUDE.md":
        return False
    if md_path.is_symlink():
        return True
    try:
        content = md_path.read_text(encoding="utf-8").strip()
    except OSError:
        return False
    return content == "AGENTS.md"


def strip_yaml_comment(raw: str) -> str:
    in_single = False
    in_double = False
    escaped = False
    for idx, ch in enumerate(raw):
        if escaped:
            escaped = False
            continue
        if in_double and ch == "\\":
            escaped = True
            continue
        if ch == "'" and not in_double:
            in_single = not in_single
        elif ch == '"' and not in_single:
            in_double = not in_double
        elif ch == "#" and not in_single and not in_double:
            if idx == 0 or raw[idx - 1].isspace():
                return raw[:idx].rstrip()
    return raw.rstrip()


def parse_yaml_scalar(value: str, path: Path, line_no: int) -> str:
    val = value.strip()
    if not val:
        raise ValueError(f"{path}:{line_no}: empty YAML value")
    if len(val) >= 2 and val[0] == '"' and val[-1] == '"':
        inner = val[1:-1]
        return inner.replace('\\"', '"').replace("\\\\", "\\")
    if len(val) >= 2 and val[0] == "'" and val[-1] == "'":
        return val[1:-1].replace("''", "'")
    return val


def parse_i18n_yaml(path: Path) -> I18nManifest:
    en_file: str | None = None
    zh_file: str | None = None
    in_sections = False
    raw_sections: list[tuple[int, dict[str, str]]] = []
    current: dict[str, str] | None = None

    lines = path.read_text(encoding="utf-8").splitlines()
    for line_no, raw_line in enumerate(lines, start=1):
        cleaned = strip_yaml_comment(raw_line)
        if not cleaned.strip():
            continue

        stripped = cleaned.lstrip(" ")
        indent = len(cleaned) - len(stripped)

        if indent == 0:
            if stripped == "sections:":
                in_sections = True
                continue
            if ":" not in stripped:
                raise ValueError(f"{path}:{line_no}: invalid YAML syntax: {raw_line!r}")
            key, val = stripped.split(":", 1)
            key = key.strip()
            if key == "en":
                en_file = parse_yaml_scalar(val, path, line_no)
            elif key == "zh":
                zh_file = parse_yaml_scalar(val, path, line_no)
            else:
                raise ValueError(f"{path}:{line_no}: unexpected top-level key '{key}'")
            continue

        if not in_sections:
            raise ValueError(f"{path}:{line_no}: unexpected indentation before 'sections:'")

        if stripped.startswith("- "):
            current = {}
            raw_sections.append((line_no, current))
            rest = stripped[2:].strip()
            if rest:
                if ":" not in rest:
                    raise ValueError(f"{path}:{line_no}: invalid list item: {raw_line!r}")
                k, v = rest.split(":", 1)
                current[k.strip()] = parse_yaml_scalar(v, path, line_no)
            continue

        if current is None:
            raise ValueError(f"{path}:{line_no}: property outside section item")
        if ":" not in stripped:
            raise ValueError(f"{path}:{line_no}: invalid section property: {raw_line!r}")
        k, v = stripped.split(":", 1)
        current[k.strip()] = parse_yaml_scalar(v, path, line_no)

    if not en_file or not zh_file:
        raise ValueError(f"{path}: missing required top-level 'en' or 'zh' field")
    if not raw_sections:
        raise ValueError(f"{path}: 'sections' list must not be empty")

    sections: list[SectionSpec] = []
    seen_keys: set[str] = set()
    for line_no, item in raw_sections:
        missing = [f for f in ("key", "level", "en", "zh") if f not in item]
        if missing:
            raise ValueError(f"{path}:{line_no}: section missing fields: {', '.join(missing)}")
        sec_key = item["key"]
        if sec_key in seen_keys:
            raise ValueError(f"{path}:{line_no}: duplicate section key '{sec_key}'")
        seen_keys.add(sec_key)
        try:
            level = int(item["level"])
        except ValueError as exc:
            raise ValueError(f"{path}:{line_no}: invalid level '{item['level']}'") from exc
        if level < 1 or level > 6:
            raise ValueError(f"{path}:{line_no}: heading level must be 1..6, got {level}")
        sections.append(SectionSpec(key=sec_key, level=level, en=item["en"], zh=item["zh"]))

    return I18nManifest(en=en_file, zh=zh_file, sections=sections)


def extract_headings(md_path: Path) -> list[Heading]:
    headings: list[Heading] = []
    in_fence = False
    fence_char = ""
    fence_len = 0

    for line_no, line in enumerate(md_path.read_text(encoding="utf-8").splitlines(), start=1):
        if in_fence:
            close_re = re.compile(rf"^ {{0,3}}{re.escape(fence_char)}{{{fence_len},}}\s*$")
            if close_re.match(line):
                in_fence = False
            continue

        open_match = FENCE_OPEN_RE.match(line)
        if open_match:
            token = open_match.group(1)
            in_fence = True
            fence_char = token[0]
            fence_len = len(token)
            continue

        heading_match = ATX_HEADING_RE.match(line)
        if heading_match:
            level = len(heading_match.group(1))
            text = heading_match.group(2).strip()
            headings.append(Heading(line=line_no, level=level, text=text))

    return headings


def github_slug(heading_text: str) -> str:
    # Strip common inline Markdown wrappers while keeping inner text.
    text = re.sub(r"`([^`]*)`", r"\1", heading_text)
    text = re.sub(r"!\[([^\]]*)\]\([^)]+\)", r"\1", text)
    text = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", text)
    text = text.strip().lower()

    out: list[str] = []
    for ch in text:
        if ch == " ":
            out.append("-")
        elif ch in ("-", "_"):
            out.append(ch)
        else:
            cat = unicodedata.category(ch)
            # Keep letters, marks, numbers (includes ASCII and CJK characters).
            if cat[0] in ("L", "M", "N"):
                out.append(ch)
    return "".join(out)


def extract_anchors(md_path: Path) -> set[str]:
    anchors: set[str] = set()
    counts: dict[str, int] = {}
    for heading in extract_headings(md_path):
        base = github_slug(heading.text)
        count = counts.get(base, 0)
        slug = base if count == 0 else f"{base}-{count}"
        counts[base] = count + 1
        anchors.add(slug)
    return anchors


def check_trio_and_headings(repo_root: Path, errors: list[str]) -> int:
    trios: dict[tuple[Path, str], set[str]] = {}

    for path in sorted(repo_root.rglob("*")):
        if not path.is_file():
            continue
        rel = path.relative_to(repo_root)
        if is_ignored_path(rel):
            continue

        name = path.name
        if name.endswith(".zh.md"):
            base = name[: -len(".zh.md")]
            trios.setdefault((path.parent, base), set()).add("zh")
        elif name.endswith(".i18n.yaml"):
            base = name[: -len(".i18n.yaml")]
            trios.setdefault((path.parent, base), set()).add("yaml")

    checked_trios = 0
    for (directory, base), _ in sorted(trios.items()):
        rel_dir = directory.relative_to(repo_root)
        display_prefix = str(rel_dir / base) if str(rel_dir) != "." else base

        if directory == repo_root and base in ("AGENTS", "CLAUDE"):
            errors.append(
                f"[single-language] {display_prefix}: AGENTS.md / CLAUDE.md must remain single-language"
            )
            continue

        en_path = directory / f"{base}.md"
        zh_path = directory / f"{base}.zh.md"
        yaml_path = directory / f"{base}.i18n.yaml"

        missing = [p.relative_to(repo_root).as_posix() for p in (en_path, zh_path, yaml_path) if not p.exists()]
        if missing:
            errors.append(
                f"[trio-incomplete] '{display_prefix}' is missing required file(s): {', '.join(missing)}"
            )
            continue

        try:
            manifest = parse_i18n_yaml(yaml_path)
        except ValueError as exc:
            errors.append(f"[yaml-invalid] {exc}")
            continue

        if manifest.en != en_path.name:
            errors.append(
                f"[yaml-mismatch] {yaml_path.relative_to(repo_root).as_posix()}: "
                f"'en' is '{manifest.en}', expected '{en_path.name}'"
            )
        if manifest.zh != zh_path.name:
            errors.append(
                f"[yaml-mismatch] {yaml_path.relative_to(repo_root).as_posix()}: "
                f"'zh' is '{manifest.zh}', expected '{zh_path.name}'"
            )

        checked_trios += 1
        compare_headings(repo_root, en_path, manifest.sections, "en", errors)
        compare_headings(repo_root, zh_path, manifest.sections, "zh", errors)

    return checked_trios


def compare_headings(
    repo_root: Path,
    md_path: Path,
    sections: list[SectionSpec],
    lang: str,
    errors: list[str],
) -> None:
    rel_md = md_path.relative_to(repo_root).as_posix()
    actual = extract_headings(md_path)
    min_len = min(len(actual), len(sections))

    for idx in range(min_len):
        h = actual[idx]
        sec = sections[idx]
        expected_text = sec.en if lang == "en" else sec.zh
        if h.level != sec.level or h.text != expected_text:
            errors.append(
                f"[heading-mismatch] {rel_md}:{h.line} (section #{idx + 1} '{sec.key}'): "
                f"expected '{'#' * sec.level} {expected_text}', "
                f"got '{'#' * h.level} {h.text}'"
            )

    if len(actual) > len(sections):
        for extra in actual[len(sections) :]:
            errors.append(
                f"[orphan-heading] {rel_md}:{extra.line}: unregistered heading "
                f"'{'#' * extra.level} {extra.text}'"
            )
    elif len(sections) > len(actual):
        for missing in sections[len(actual) :]:
            expected_text = missing.en if lang == "en" else missing.zh
            errors.append(
                f"[missing-heading] {rel_md}: missing section '{missing.key}' "
                f"('{'#' * missing.level} {expected_text}')"
            )


def normalize_link_target(raw_target: str) -> str:
    target = raw_target.strip()
    if target.startswith("<") and ">" in target:
        return target[1 : target.index(">")].strip()
    # Strip optional Markdown link title: path "title" or path 'title'
    parts = target.split(None, 1)
    return parts[0] if parts else ""


def check_links_and_anchors(repo_root: Path, errors: list[str]) -> int:
    md_files: list[Path] = []
    for path in sorted(repo_root.rglob("*.md")):
        if not path.is_file():
            continue
        rel = path.relative_to(repo_root)
        if is_ignored_path(rel) or is_claude_pointer(repo_root, path):
            continue
        md_files.append(path)

    anchor_cache: dict[Path, set[str]] = {}

    def get_anchors(target_md: Path) -> set[str]:
        resolved = target_md.resolve()
        if resolved not in anchor_cache:
            anchor_cache[resolved] = extract_anchors(resolved)
        return anchor_cache[resolved]

    link_count = 0
    for md_path in md_files:
        rel_md = md_path.relative_to(repo_root).as_posix()
        in_fence = False
        fence_char = ""
        fence_len = 0

        for line_no, line in enumerate(md_path.read_text(encoding="utf-8").splitlines(), start=1):
            if in_fence:
                close_re = re.compile(rf"^ {{0,3}}{re.escape(fence_char)}{{{fence_len},}}\s*$")
                if close_re.match(line):
                    in_fence = False
                continue

            open_match = FENCE_OPEN_RE.match(line)
            if open_match:
                token = open_match.group(1)
                in_fence = True
                fence_char = token[0]
                fence_len = len(token)
                continue

            # Remove inline code spans so examples like `[a](b)` do not trigger false positives.
            scrubbed = INLINE_CODE_RE.sub("", line)
            for match in LINK_RE.finditer(scrubbed):
                target = normalize_link_target(match.group(1))
                if not target or target.startswith(EXTERNAL_SCHEMES):
                    continue

                link_count += 1
                if "#" in target:
                    path_part, anchor_part = target.split("#", 1)
                else:
                    path_part, anchor_part = target, ""

                if path_part:
                    decoded_path = unquote(path_part)
                    if decoded_path.startswith("/"):
                        resolved_target = (repo_root / decoded_path.lstrip("/")).resolve()
                    else:
                        resolved_target = (md_path.parent / decoded_path).resolve()

                    if not resolved_target.exists():
                        errors.append(
                            f"[broken-link] {rel_md}:{line_no}: target '{target}' does not exist"
                        )
                        continue
                else:
                    resolved_target = md_path.resolve()

                if anchor_part:
                    if not resolved_target.is_file():
                        errors.append(
                            f"[broken-anchor] {rel_md}:{line_no}: anchor '#{anchor_part}' "
                            f"targets non-file path '{target}'"
                        )
                        continue
                    if resolved_target.suffix.lower() != ".md":
                        if not GITHUB_LINE_ANCHOR_RE.match(anchor_part):
                            errors.append(
                                f"[broken-anchor] {rel_md}:{line_no}: anchor '#{anchor_part}' "
                                f"is not a valid line anchor (e.g. #L10 or #L10-L20) for '{target}'"
                            )
                        continue
                    decoded_anchor = unquote(anchor_part).strip().lower()
                    valid_anchors = get_anchors(resolved_target)
                    if decoded_anchor not in valid_anchors:
                        errors.append(
                            f"[broken-anchor] {rel_md}:{line_no}: anchor '#{anchor_part}' "
                            f"not found in '{resolved_target.relative_to(repo_root.resolve()).as_posix()}'"
                        )

    return link_count


def check_agents_budget(repo_root: Path, errors: list[str]) -> tuple[int, int]:
    agents_path = repo_root / "AGENTS.md"
    if not agents_path.is_file():
        errors.append("[agents-missing] Root AGENTS.md is missing")
        return 0, 0

    text = agents_path.read_text(encoding="utf-8")
    lines = len(text.splitlines())
    words = len(text.split())

    if lines > MAX_AGENTS_LINES:
        errors.append(
            f"[agents-budget] AGENTS.md has {lines} lines (max {MAX_AGENTS_LINES}); "
            "move detailed specs into docs/ and link to them"
        )
    if words > MAX_AGENTS_WORDS:
        errors.append(
            f"[agents-budget] AGENTS.md has {words} words (max {MAX_AGENTS_WORDS}); "
            "move detailed specs into docs/ and link to them"
        )
    return lines, words


def main() -> int:
    parser = argparse.ArgumentParser(description="Validate bilingual docs, links, and AGENTS.md budget.")
    parser.add_argument(
        "--root",
        type=Path,
        default=Path(__file__).resolve().parent.parent,
        help="Repository root directory (default: parent of scripts/)",
    )
    args = parser.parse_args()
    repo_root = args.root.resolve()

    errors: list[str] = []
    trio_count = check_trio_and_headings(repo_root, errors)
    link_count = check_links_and_anchors(repo_root, errors)
    agents_lines, agents_words = check_agents_budget(repo_root, errors)

    if errors:
        print(f"FAIL: docs i18n gate found {len(errors)} violation(s):", file=sys.stderr)
        for err in errors:
            print(f"  - {err}", file=sys.stderr)
        return 1

    print(
        f"PASS: docs i18n gate succeeded "
        f"(trios={trio_count}, relative_links={link_count}, "
        f"AGENTS.md={agents_lines} lines / {agents_words} words)."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
