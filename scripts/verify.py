#!/usr/bin/env python3
"""Run all local mechanical quality gates in sequence.

Exits with a non-zero code on the first failing gate.
"""

from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
from pathlib import Path


def run_step(name: str, cmd: list[str], cwd: Path) -> None:
    print(f"==> {name}", flush=True)
    result = subprocess.run(cmd, cwd=cwd, check=False)
    if result.returncode != 0:
        print(f"FAIL: {name} (exit code {result.returncode})", file=sys.stderr)
        raise SystemExit(result.returncode)


def collect_native_sources(native_dir: Path) -> list[str]:
    files: list[str] = []
    for pattern in ("*.c", "*.h"):
        for path in sorted(native_dir.rglob(pattern)):
            rel_parts = path.relative_to(native_dir).parts
            if any(part == "build" or part.startswith("build-") for part in rel_parts[:-1]):
                continue
            files.append(str(path))
    return sorted(files)


def run_native_gate(repo_root: Path) -> None:
    print("==> 7/7 C11 native engine format, build & CTest", flush=True)
    native_dir = repo_root / "native" / "gomoku-engine"
    c_files = collect_native_sources(native_dir)
    if c_files:
        res = subprocess.run(["clang-format", "--dry-run", "--Werror", *c_files], cwd=repo_root, check=False)
        if res.returncode != 0:
            print(f"FAIL: 7/7 C11 native engine format (exit code {res.returncode})", file=sys.stderr)
            raise SystemExit(res.returncode)

    build_dir = native_dir / "build-verify"
    cmake_cmd = [
        "cmake",
        "-S",
        str(native_dir),
        "-B",
        str(build_dir),
        "-G",
        "Ninja",
        "-DCMAKE_BUILD_TYPE=Release",
    ]
    for sub_name, cmd in (
        ("CMake configure", cmake_cmd),
        ("CMake build", ["cmake", "--build", str(build_dir)]),
        ("CTest", ["ctest", "--test-dir", str(build_dir), "--output-on-failure"]),
    ):
        res = subprocess.run(cmd, cwd=repo_root, check=False)
        if res.returncode != 0:
            print(f"FAIL: 7/7 {sub_name} (exit code {res.returncode})", file=sys.stderr)
            raise SystemExit(res.returncode)


def main() -> int:
    parser = argparse.ArgumentParser(description="Run all local verification gates.")
    parser.add_argument(
        "--root",
        type=Path,
        default=Path(__file__).resolve().parent.parent,
        help="Repository root directory",
    )
    parser.add_argument(
        "--skip-native",
        action="store_true",
        help="Skip C11 native engine format, build, and CTest checks",
    )
    args = parser.parse_args()
    repo_root = args.root.resolve()
    py = sys.executable

    run_step("1/7 Docs & bilingual i18n gate", [py, "scripts/check_docs_i18n.py"], repo_root)
    run_step("2/7 Architecture dependency & anti-bypass gate", [py, "scripts/check_architecture.py"], repo_root)
    run_step("3/7 C# formatting gate (dotnet format)", ["dotnet", "format", "Gomoku.sln", "--verify-no-changes"], repo_root)
    run_step("4/7 C# strict Release build", ["dotnet", "build", "Gomoku.sln", "-c", "Release"], repo_root)

    results_dir = repo_root / "tests" / "Gomoku.Tests" / "TestResults"
    if results_dir.exists():
        shutil.rmtree(results_dir)
    run_step(
        "5/7 Unit tests with Debug IL coverage collection",
        [
            "dotnet",
            "test",
            "tests/Gomoku.Tests/Gomoku.Tests.csproj",
            "-c",
            "Debug",
            "--collect:XPlat Code Coverage",
        ],
        repo_root,
    )
    run_step("6/7 Tiered per-file 100% coverage gate", [py, "scripts/check_coverage.py"], repo_root)

    if not args.skip_native:
        run_native_gate(repo_root)

    print("ALL GATES PASSED.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
