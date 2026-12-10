#!/usr/bin/env python3
"""Mechanical architecture boundary and anti-bypass gate.

Enforces AGENTS.md architectural invariants (any violation exits with code 1):
1. Project dependency matrix:
   - Gomoku.Core: zero ProjectReference, zero PackageReference.
   - Gomoku.Ai: only Gomoku.Core.
   - Gomoku.Benchmark: only Gomoku.Core, Gomoku.Ai.
   - Gomoku.Maui: only Gomoku.Core, Gomoku.Ai.
2. Layer isolation inside Gomoku.Core:
   - Domain/ must never reference Gomoku.Core.Application.
3. No quality-gate bypasses in production code:
   - No '#pragma warning disable' anywhere under src/.
   - No '[ExcludeFromCodeCoverage]' under src/Gomoku.Core/ or src/Gomoku.Ai/Managed/.
"""

from __future__ import annotations

import argparse
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ALLOWED_PROJECT_REFS: dict[str, set[str]] = {
    "Gomoku.Core": set(),
    "Gomoku.Ai": {"Gomoku.Core"},
    "Gomoku.Benchmark": {"Gomoku.Core", "Gomoku.Ai"},
    "Gomoku.Maui": {"Gomoku.Core", "Gomoku.Ai"},
}

FORBID_PACKAGES_IN = {"Gomoku.Core"}

PRAGMA_DISABLE_RE = re.compile(r"^\s*#pragma\s+warning\s+disable\b")
EXCLUDE_COVERAGE_RE = re.compile(r"\[\s*(?:System\.Diagnostics\.CodeAnalysis\.)?ExcludeFromCodeCoverage\b")
DOMAIN_APP_REF_RE = re.compile(r"\bGomoku\.Core\.Application\b")


def strip_xml_ns(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def check_csproj_boundaries(repo_root: Path, errors: list[str]) -> int:
    src_dir = repo_root / "src"
    if not src_dir.is_dir():
        return 0

    checked = 0
    for csproj in sorted(src_dir.glob("*/*.csproj")):
        proj_name = csproj.stem
        rel = csproj.relative_to(repo_root).as_posix()
        checked += 1

        if proj_name not in ALLOWED_PROJECT_REFS:
            continue

        allowed_refs = ALLOWED_PROJECT_REFS[proj_name]
        tree = ET.parse(csproj)
        root = tree.getroot()

        for elem in root.iter():
            tag = strip_xml_ns(elem.tag)
            if tag == "ProjectReference":
                inc = elem.attrib.get("Include", "")
                target_name = Path(inc.replace("\\", "/")).stem
                if target_name not in allowed_refs:
                    errors.append(
                        f"[dep-boundary] {rel}: forbidden ProjectReference '{target_name}' "
                        f"(allowed: {sorted(allowed_refs) or 'none'})"
                    )
            elif tag == "PackageReference" and proj_name in FORBID_PACKAGES_IN:
                pkg = elem.attrib.get("Include", "(unknown)")
                errors.append(
                    f"[dep-boundary] {rel}: forbidden PackageReference '{pkg}' "
                    f"({proj_name} must have zero external NuGet dependencies)"
                )

    return checked


def check_source_invariants(repo_root: Path, errors: list[str]) -> int:
    src_dir = repo_root / "src"
    if not src_dir.is_dir():
        return 0

    checked = 0
    for cs_file in sorted(src_dir.rglob("*.cs")):
        rel = cs_file.relative_to(repo_root).as_posix()
        if "/obj/" in rel or "/bin/" in rel:
            continue

        checked += 1
        is_domain = rel.startswith("src/Gomoku.Core/Domain/")
        is_mandatory_cov = rel.startswith("src/Gomoku.Core/") or rel.startswith("src/Gomoku.Ai/Managed/")

        for line_no, line in enumerate(cs_file.read_text(encoding="utf-8").splitlines(), start=1):
            if PRAGMA_DISABLE_RE.search(line):
                errors.append(
                    f"[no-pragma-disable] {rel}:{line_no}: '#pragma warning disable' is forbidden in src/"
                )
            if is_mandatory_cov and EXCLUDE_COVERAGE_RE.search(line):
                errors.append(
                    f"[no-coverage-bypass] {rel}:{line_no}: [ExcludeFromCodeCoverage] is forbidden in mandatory coverage scope"
                )
            if is_domain and DOMAIN_APP_REF_RE.search(line):
                errors.append(
                    f"[layer-violation] {rel}:{line_no}: Domain/ must never reference Gomoku.Core.Application"
                )

    return checked


def main() -> int:
    parser = argparse.ArgumentParser(description="Verify architecture dependency boundaries and anti-bypass rules.")
    parser.add_argument(
        "--root",
        type=Path,
        default=Path(__file__).resolve().parent.parent,
        help="Repository root directory",
    )
    args = parser.parse_args()
    repo_root = args.root.resolve()

    errors: list[str] = []
    proj_count = check_csproj_boundaries(repo_root, errors)
    file_count = check_source_invariants(repo_root, errors)

    if errors:
        print(f"FAIL: architecture gate found {len(errors)} violation(s):", file=sys.stderr)
        for err in errors:
            print(f"  - {err}", file=sys.stderr)
        return 1

    print(
        f"PASS: architecture gate succeeded "
        f"(projects={proj_count}, source_files={file_count})."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
