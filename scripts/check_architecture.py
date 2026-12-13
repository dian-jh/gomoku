#!/usr/bin/env python3
"""Mechanical architecture boundary and anti-bypass gate.

Enforces AGENTS.md architectural invariants (any violation exits with code 1):
1. Project dependency matrix (fail-closed for all src/* and tests/* projects):
   - Gomoku.Core: zero ProjectReference, zero PackageReference.
   - Gomoku.Ai: only Gomoku.Core.
   - Gomoku.Benchmark: only Gomoku.Core, Gomoku.Ai.
   - Gomoku.Web: only Gomoku.Core, Gomoku.Ai.
   - Gomoku.Maui: only Gomoku.Core, Gomoku.Ai.
   - Gomoku.Tests: only Gomoku.Core, Gomoku.Ai, Gomoku.Benchmark, Gomoku.Web (never Gomoku.Maui).
2. Layer isolation inside Gomoku.Core:
   - Domain/ must never reference Gomoku.Core.Application, System.IO, System.Net,
     System.Timers, System.Threading.Tasks, or System.Threading.Thread.
3. No quality-gate bypasses in production or test code:
   - No '#pragma warning disable' or '[SuppressMessage]' in src/ or tests/.
   - No '[ExcludeFromCodeCoverage]' under src/Gomoku.Core/ or src/Gomoku.Ai/Managed/.
   - No '<NoWarn>', '<WarningsNotAsErrors>', or '<TreatWarningsAsErrors>false</TreatWarningsAsErrors>'
     in any .csproj under src/ or tests/.
"""

from __future__ import annotations

import argparse
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ALLOWED_SRC_PROJECT_REFS: dict[str, set[str]] = {
    "Gomoku.Core": set(),
    "Gomoku.Ai": {"Gomoku.Core"},
    "Gomoku.Benchmark": {"Gomoku.Core", "Gomoku.Ai"},
    "Gomoku.Web": {"Gomoku.Core", "Gomoku.Ai"},
    "Gomoku.Maui": {"Gomoku.Core", "Gomoku.Ai"},
}

ALLOWED_TEST_PROJECT_REFS: dict[str, set[str]] = {
    "Gomoku.Tests": {"Gomoku.Core", "Gomoku.Ai", "Gomoku.Benchmark", "Gomoku.Web"},
}

FORBID_PACKAGES_IN = {"Gomoku.Core"}

PRAGMA_DISABLE_RE = re.compile(r"^\s*#pragma\s+warning\s+disable\b")
SUPPRESS_MSG_RE = re.compile(r"\[\s*(?:System\.Diagnostics\.CodeAnalysis\.)?SuppressMessage\b")
EXCLUDE_COVERAGE_RE = re.compile(r"\[\s*(?:System\.Diagnostics\.CodeAnalysis\.)?ExcludeFromCodeCoverage\b")
DOMAIN_FORBIDDEN_RE = re.compile(
    r"\b(?:Gomoku\.Core\.Application|System\.IO|System\.Net|System\.Timers|System\.Threading\.Tasks|Thread\.)\b"
)


def strip_xml_ns(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def check_csproj_group(
    repo_root: Path,
    base_dir: Path,
    allowed_matrix: dict[str, set[str]],
    errors: list[str],
) -> int:
    if not base_dir.is_dir():
        return 0

    checked = 0
    for csproj in sorted(base_dir.glob("*/*.csproj")):
        proj_name = csproj.stem
        rel = csproj.relative_to(repo_root).as_posix()
        checked += 1

        if proj_name not in allowed_matrix:
            errors.append(
                f"[dep-boundary] {rel}: unregistered project '{proj_name}' "
                f"(fail-closed: register it in AGENTS.md and scripts/check_architecture.py)"
            )
            continue

        allowed_refs = allowed_matrix[proj_name]
        tree = ET.parse(csproj)
        root = tree.getroot()

        for elem in root.iter():
            tag = strip_xml_ns(elem.tag)
            text = (elem.text or "").strip()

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
            elif tag in {"NoWarn", "WarningsNotAsErrors"} and text:
                errors.append(
                    f"[no-warning-bypass] {rel}: <{tag}> is forbidden in project files"
                )
            elif tag == "TreatWarningsAsErrors" and text.lower() == "false":
                errors.append(
                    f"[no-warning-bypass] {rel}: <TreatWarningsAsErrors>false</TreatWarningsAsErrors> is forbidden"
                )
            elif tag == "AnalysisLevel" and text.lower() in {"none", "4", "5", "6", "7", "8"}:
                errors.append(
                    f"[no-warning-bypass] {rel}: lowering <AnalysisLevel> to '{text}' is forbidden"
                )

    return checked


def check_csproj_boundaries(repo_root: Path, errors: list[str]) -> int:
    count = check_csproj_group(repo_root, repo_root / "src", ALLOWED_SRC_PROJECT_REFS, errors)
    count += check_csproj_group(repo_root, repo_root / "tests", ALLOWED_TEST_PROJECT_REFS, errors)
    return count


def check_source_invariants(repo_root: Path, errors: list[str]) -> int:
    checked = 0
    for root_name in ("src", "tests"):
        base_dir = repo_root / root_name
        if not base_dir.is_dir():
            continue

        for cs_file in sorted(base_dir.rglob("*.cs")):
            rel = cs_file.relative_to(repo_root).as_posix()
            if "/obj/" in rel or "/bin/" in rel:
                continue

            checked += 1
            is_domain = rel.startswith("src/Gomoku.Core/Domain/")
            is_mandatory_cov = rel.startswith("src/Gomoku.Core/") or rel.startswith("src/Gomoku.Ai/Managed/")

            for line_no, line in enumerate(cs_file.read_text(encoding="utf-8").splitlines(), start=1):
                if PRAGMA_DISABLE_RE.search(line):
                    errors.append(
                        f"[no-pragma-disable] {rel}:{line_no}: '#pragma warning disable' is forbidden"
                    )
                if SUPPRESS_MSG_RE.search(line):
                    errors.append(
                        f"[no-suppress-message] {rel}:{line_no}: [SuppressMessage] is forbidden"
                    )
                if is_mandatory_cov and EXCLUDE_COVERAGE_RE.search(line):
                    errors.append(
                        f"[no-coverage-bypass] {rel}:{line_no}: [ExcludeFromCodeCoverage] is forbidden in mandatory coverage scope"
                    )
                if is_domain and DOMAIN_FORBIDDEN_RE.search(line):
                    errors.append(
                        f"[layer-violation] {rel}:{line_no}: Domain/ must remain pure (no Application/IO/Net/Timers/Tasks/Thread)"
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
