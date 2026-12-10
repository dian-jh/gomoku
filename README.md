# Gomoku

[English](./README.md) | [中文](./README.zh.md)

A decoupled, cross-platform Gomoku (Five in a Row / Renju) system designed for deterministic rule enforcement, multi-algorithm AI benchmarking, and high-performance native C11 search engines.

## Overview

- **Core Logic (`Gomoku.Core`)**: Pure `.NET 10` (LTS) library with zero UI, IO, or platform dependencies. Implements the internal `17×17` sentinel board, storage-agnostic `15×15` snapshots, pluggable `IRuleEngine` (`Freestyle` / `Standard` / `Renju`), three-tier event system, `GameController` state machine, and unified `IActor` abstractions.
- **AI & Interop (`Gomoku.Ai`)**: Managed C# baseline engines (`Random`, `Greedy`) and `LibraryImport` P/Invoke bindings to the native C11 engine.
- **Native Engine (`native/gomoku-engine`)**: Pure C11 + CMake library compiled to `gomoku_engine.dll` (Windows) and `libgomoku_engine.so` (Android `arm64-v8a`), exposing an explicit-handle C ABI with zero global mutable state.
- **Benchmark CLI (`Gomoku.Benchmark`)**: Headless multi-core match runner for head-to-head and round-robin AI evaluation.
- **UI Host (`Gomoku.Maui`)**: `.NET MAUI` client (Android primary target + Windows local debugging) consuming read-only events from `GameController`.

## Architecture

Dependency direction is strictly unidirectional:

```text
  [Gomoku.Maui]              [Gomoku.Benchmark]           [Gomoku.Tests]
  (UI / Host)                (Headless CLI)               (xUnit / Native)
       │  │                       │  │                      │    │    │
       │  └──────────┐            │  └─────────┐            │    │    │
       ▼             ▼            ▼            ▼            ▼    │    ▼
       │         +--------------------------------------+        │
       │         |              Gomoku.Ai               |<-------+
       │         | Managed Engines | C11 Native Adapter |
       │         +------------------+-------------------+
       │                            │
       ▼                            ▼
  +------------------------------------------------------+
  |                     Gomoku.Core                      |
  |        Domain (Board, Rules) + Application           |
  |        (Controller, Events, IActor, Ports)           |
  +------------------------------------------------------+
                                    │
                            C ABI (P/Invoke)
                                    ▼
  +------------------------------------------------------+
  |             native/gomoku-engine (C11)               |
  |       gomoku_engine.dll / libgomoku_engine.so        |
  +------------------------------------------------------+
```

## Technical Baseline

| Component | Baseline |
| :--- | :--- |
| Managed Runtime | `.NET 10` (LTS, pinned via `global.json`) |
| Native Engine | `C11` (`CMAKE_C_EXTENSIONS OFF`) + `CMake >= 3.21` |
| Testing | `xUnit`, `coverlet.collector`, `CTest` + `ASan` / `UBSan` |
| Versioning | Semantic Versioning 2.0.0 (`Directory.Build.props` as single version source) |
| Commit Format | Conventional Commits (`<type>(<scope>): <summary>`) |

## Engineering Governance

All human contributors and AI agents must follow [AGENTS.md](./AGENTS.md) (symlinked as [CLAUDE.md](./CLAUDE.md)).

Key principles:
- **Mechanical quality gates over prose guidelines**: Every checkable rule is enforced by a script or CI check that exits non-zero on violation.
- **Invariants before implementation**: Module boundaries, concurrency semantics, and data ownership are locked before writing feature code.
- **Tiered verification**: Mandatory 100% per-file (line + branch) coverage on deterministic core logic (`Gomoku.Core`, `Gomoku.Ai/Managed`), integration smoke tests for native interop, `ASan/UBSan` for C11, and zero coverage-padding tests on UI/CLI glue.

## Local Setup

After cloning the repository, enable the version-controlled Git hooks once:

```bash
git config core.hooksPath .githooks
```

This activates:
- `pre-commit`: runs `python scripts/check_docs_i18n.py` and `python scripts/check_architecture.py` to block unsynced bilingual docs, broken relative links/anchors, oversized `AGENTS.md`, or architecture boundary/anti-bypass violations.
- `commit-msg`: enforces Conventional Commits (`<type>(<scope>): <summary>`).

Run all local quality gates before committing:

```bash
python scripts/verify.py
```

## Project Status

Repository initialized with project identity, engineering invariants, mechanical quality gates, walking skeleton (`Gomoku.Core`, `Gomoku.Ai`, `Gomoku.Tests`, `native/gomoku-engine`), and detailed design specifications under [docs/design.md](./docs/design.md).

## License

[MIT](./LICENSE)
