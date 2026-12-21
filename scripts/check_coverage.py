#!/usr/bin/env python3
"""Tiered coverage gate for Coverlet Cobertura XML.

Mandatory coverage scopes (per AGENTS.md):
  - src/Gomoku.Core/**/*.cs
  - src/Gomoku.Ai/Managed/**/*.cs

Thresholds:
  - Aggregate across mandatory scope: >= 98.0% line, >= 95.0% branch.
  - Per-file floor for behavioral files: >= 95.0% line, >= 90.0% branch.
  - Pure data/contract DTO files: >= 90.0% line (no mandatory branch floor to avoid
    coverage-padding tests for boilerplate record equality/getters).

Excluded from coverage gates by design:
  - src/Gomoku.Ai/Native/** (integration smoke tests only)
  - src/Gomoku.Benchmark/**, src/Gomoku.Web/**, src/Gomoku.Maui/** (0% mandatory gate)
"""

from __future__ import annotations

import argparse
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

MANDATORY_PREFIXES = (
    "src/Gomoku.Core/",
    "src/Gomoku.Ai/Managed/",
)

# Pure immutable data/event/contract DTO files exempt from per-file branch floor.
DTO_CONTRACT_FILES = {
    "src/Gomoku.Core/Application/Actors/ActorDescriptor.cs",
    "src/Gomoku.Core/Application/Actors/SearchProgress.cs",
    "src/Gomoku.Core/Application/Actors/SearchRequest.cs",
    "src/Gomoku.Core/Application/Controller/ControllerStateSnapshot.cs",
    "src/Gomoku.Core/Application/Controller/GameEndInfo.cs",
    "src/Gomoku.Core/Application/Controller/MatchSummary.cs",
    "src/Gomoku.Core/Application/Events/EventSubscription.cs",
    "src/Gomoku.Core/Application/Events/GameEvent.cs",
    "src/Gomoku.Core/Application/Events/HookContext.cs",
    "src/Gomoku.Core/Application/Events/HookDescriptors.cs",
    "src/Gomoku.Core/Application/Events/HookPayloads.cs",
    "src/Gomoku.Core/Application/Events/HookResult.cs",
    "src/Gomoku.Core/Domain/Rules/RuleEvalResult.cs",
}

AGGREGATE_LINE_MIN = 98.0
AGGREGATE_BRANCH_MIN = 95.0
PER_FILE_LINE_MIN = 95.0
PER_FILE_BRANCH_MIN = 90.0
DTO_LINE_MIN = 90.0

BRANCH_COND_RE = re.compile(r"\((\d+)/(\d+)\)")


def resolve_cobertura_sources(root: ET.Element) -> list[Path]:
    sources: list[Path] = []
    for src_elem in root.findall("./sources/source"):
        text = (src_elem.text or "").strip()
        if text:
            sources.append(Path(text))
    return sources


def normalize_rel_path(
    raw_filename: str,
    repo_root: Path,
    sources: list[Path] | None = None,
) -> str | None:
    normalized = raw_filename.replace("\\", "/")
    root_posix = repo_root.resolve().as_posix().rstrip("/")

    # Case 0: Cobertura <sources><source> prefix + relative filename
    if sources:
        for source_dir in sources:
            candidate = (source_dir / raw_filename).resolve()
            cand_posix = candidate.as_posix()
            if candidate.is_file() and cand_posix.lower().startswith(root_posix.lower() + "/"):
                return cand_posix[len(root_posix) + 1 :]

    # Case 1: absolute path matching repo root (case-insensitive on Windows)
    if normalized.lower().startswith(root_posix.lower() + "/"):
        return normalized[len(root_posix) + 1 :]

    # Case 2: relative path already starting with src/
    if normalized.startswith("src/"):
        return normalized

    # Case 3: Coverlet relative path without leading src/ (e.g., Gomoku.Core/...)
    if normalized.startswith("Gomoku.Core/") or normalized.startswith("Gomoku.Ai/"):
        return f"src/{normalized}"

    # Case 4: find /src/ marker in path
    marker = "/src/"
    idx = normalized.lower().find(marker)
    if idx != -1:
        return "src/" + normalized[idx + len(marker) :]

    return None


def is_mandatory_file(rel_path: str) -> bool:
    if not rel_path.endswith(".cs"):
        return False
    return any(rel_path.startswith(prefix) for prefix in MANDATORY_PREFIXES)


def find_latest_cobertura(results_dir: Path) -> Path | None:
    candidates = list(results_dir.rglob("coverage.cobertura.xml"))
    if not candidates:
        return None
    return max(candidates, key=lambda p: p.stat().st_mtime)


def main() -> int:
    parser = argparse.ArgumentParser(description="Enforce 100% per-file line and branch coverage.")
    parser.add_argument(
        "--root",
        type=Path,
        default=Path(__file__).resolve().parent.parent,
        help="Repository root directory",
    )
    parser.add_argument(
        "--report",
        type=Path,
        default=None,
        help="Path to coverage.cobertura.xml (defaults to latest under tests/Gomoku.Tests/TestResults)",
    )
    args = parser.parse_args()
    repo_root = args.root.resolve()

    report_path = args.report
    if report_path is None:
        report_path = find_latest_cobertura(repo_root / "tests" / "Gomoku.Tests" / "TestResults")

    if report_path is None or not report_path.is_file():
        print(
            "FAIL: coverage gate could not find coverage.cobertura.xml. "
            "Run dotnet test --collect:\"XPlat Code Coverage\" first.",
            file=sys.stderr,
        )
        return 1

    tree = ET.parse(report_path)
    root = tree.getroot()
    sources = resolve_cobertura_sources(root)

    # Merge lines & branches across multiple <class> entries sharing the same source file.
    file_lines: dict[str, dict[int, int]] = {}
    file_branches: dict[str, dict[int, tuple[int, int]]] = {}

    for cls in root.findall(".//class"):
        raw_filename = cls.attrib.get("filename", "")
        rel_path = normalize_rel_path(raw_filename, repo_root, sources)
        if rel_path is None or not is_mandatory_file(rel_path):
            continue

        lines_map = file_lines.setdefault(rel_path, {})
        branches_map = file_branches.setdefault(rel_path, {})

        for line_elem in cls.findall("./lines/line"):
            line_no = int(line_elem.attrib["number"])
            hits = int(line_elem.attrib.get("hits", "0"))
            lines_map[line_no] = max(lines_map.get(line_no, 0), hits)

            if line_elem.attrib.get("branch", "False").lower() == "true":
                cond = line_elem.attrib.get("condition-coverage", "")
                match = BRANCH_COND_RE.search(cond)
                if match:
                    covered = int(match.group(1))
                    total = int(match.group(2))
                    prev_cov, prev_tot = branches_map.get(line_no, (0, total))
                    branches_map[line_no] = (max(prev_cov, covered), max(prev_tot, total))

    if not file_lines:
        print(
            f"FAIL: coverage gate found 0 instrumented files in mandatory scopes "
            f"({', '.join(MANDATORY_PREFIXES)}) inside {report_path}.",
            file=sys.stderr,
        )
        return 1

    # Cross-check disk files in mandatory scopes so completely untested assemblies/files cannot slip through.
    disk_mandatory_files: list[str] = []
    for prefix in MANDATORY_PREFIXES:
        scope_dir = repo_root / prefix
        if not scope_dir.is_dir():
            continue
        for cs_path in sorted(scope_dir.rglob("*.cs")):
            rel = cs_path.relative_to(repo_root).as_posix()
            if "/obj/" in rel or "/bin/" in rel:
                continue
            disk_mandatory_files.append(rel)

    failures: list[str] = []
    for rel_disk in disk_mandatory_files:
        if rel_disk not in file_lines:
            # Allow pure declaration-only files (enums / interfaces with no executable bodies).
            content = (repo_root / rel_disk).read_text(encoding="utf-8")
            if re.search(r"\b(class|struct|record)\b", content):
                failures.append(
                    f"{rel_disk}: missing from coverage report (0% / untested or excluded)"
                )

    checked_files = 0
    total_lines_checked = 0
    total_lines_covered = 0
    total_branches_checked = 0
    total_branches_covered = 0

    for rel_path in sorted(file_lines):
        lines_map = file_lines[rel_path]
        branches_map = file_branches.get(rel_path, {})
        if not lines_map:
            continue

        checked_files += 1
        file_line_total = len(lines_map)
        uncovered_lines = sorted(ln for ln, hits in lines_map.items() if hits <= 0)
        file_line_covered = file_line_total - len(uncovered_lines)
        file_line_pct = (file_line_covered / file_line_total) * 100.0

        total_lines_checked += file_line_total
        total_lines_covered += file_line_covered

        file_branch_total = 0
        file_branch_covered = 0
        partial_branches: list[str] = []
        for ln in sorted(branches_map):
            cov, tot = branches_map[ln]
            file_branch_total += tot
            file_branch_covered += cov
            if cov < tot:
                partial_branches.append(f"L{ln}({cov}/{tot})")

        total_branches_checked += file_branch_total
        total_branches_covered += file_branch_covered
        file_branch_pct = (
            (file_branch_covered / file_branch_total) * 100.0 if file_branch_total > 0 else 100.0
        )

        is_dto = rel_path in DTO_CONTRACT_FILES
        line_min = DTO_LINE_MIN if is_dto else PER_FILE_LINE_MIN
        branch_min = 0.0 if is_dto else PER_FILE_BRANCH_MIN

        parts: list[str] = []
        if file_line_pct < line_min:
            parts.append(
                f"line={file_line_pct:.1f}% < {line_min:.1f}% uncovered=[{', '.join(f'L{n}' for n in uncovered_lines)}]"
            )
        if file_branch_total > 0 and file_branch_pct < branch_min:
            parts.append(
                f"branch={file_branch_pct:.1f}% < {branch_min:.1f}% partial=[{', '.join(partial_branches)}]"
            )
        if parts:
            failures.append(f"{rel_path}: {'; '.join(parts)}")

    if checked_files == 0:
        print("FAIL: coverage gate checked 0 files with executable lines.", file=sys.stderr)
        return 1

    agg_line_pct = (total_lines_covered / total_lines_checked) * 100.0 if total_lines_checked > 0 else 100.0
    agg_branch_pct = (
        (total_branches_covered / total_branches_checked) * 100.0 if total_branches_checked > 0 else 100.0
    )

    if agg_line_pct < AGGREGATE_LINE_MIN:
        failures.append(
            f"[aggregate] line coverage {agg_line_pct:.2f}% < {AGGREGATE_LINE_MIN:.1f}% "
            f"({total_lines_covered}/{total_lines_checked})"
        )
    if agg_branch_pct < AGGREGATE_BRANCH_MIN:
        failures.append(
            f"[aggregate] branch coverage {agg_branch_pct:.2f}% < {AGGREGATE_BRANCH_MIN:.1f}% "
            f"({total_branches_covered}/{total_branches_checked})"
        )

    if failures:
        print(f"FAIL: tiered coverage gate failed ({len(failures)} issue(s)):", file=sys.stderr)
        for item in failures:
            print(f"  - {item}", file=sys.stderr)
        return 1

    print(
        f"PASS: tiered coverage gate succeeded "
        f"(files={checked_files}, lines={total_lines_covered}/{total_lines_checked} [{agg_line_pct:.2f}%], "
        f"branches={total_branches_covered}/{total_branches_checked} [{agg_branch_pct:.2f}%])."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
