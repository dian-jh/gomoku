# AGENTS.md

Operational rules, architectural boundaries, runtime invariants, and mechanical quality gates for all AI agents and human contributors working in this repository.

---

## 1. Core Engineering Principles

### 1.1 Mechanical Quality Gates Over Prose Guidelines

**Every convention that can be checked by a machine MUST be backed by an automated command returning a non-zero exit code (`exit != 0`) and wired into local Git hooks and CI.**

- Prose documentation rots under high-frequency iteration; automated gates do not.
- If you introduce a new architectural rule, formatting standard, or contract constraint, pair it with a mechanical check whenever feasible.
- Never bypass quality gates (`git commit --no-verify`, `#pragma warning disable`, blanket `[ExcludeFromCodeCoverage]`, or weakening analyzer severity) to make a check pass. Fix the root cause.

### 1.2 Spec-Driven Development & Bilingual Docs
- Detailed design specifications live in `docs/` (Single Source of Truth); do not guess or silently deviate from contracts.
- **Bilingual Trio Rule**: Any document managed by `.i18n.yaml` (`<name>.md` + `<name>.zh.md` + `<name>.i18n.yaml`) MUST update all three files in the same PR. Updating only one language is forbidden.
- **Single-Language Files**: Root `AGENTS.md` (and `CLAUDE.md` symlink) stays single-language and concise (`<= 150` lines, `<= 1600` words); link long details to `docs/`.
- Enforced mechanically by `python scripts/check_docs_i18n.py` (trio completeness, heading alignment, link/anchor validity, `AGENTS.md` budget).

### 1.3 Zero AI Slop

- **No speculative abstractions**: Do not add unused interfaces, empty `IRepository` layers, EF Core/database scaffolding, or "future-proofing" indirection that has no current caller.
- **No coverage-padding tests**: Assert meaningful behavior, invariants, or edge cases; never add test-only `internal` hooks to production classes just to chase coverage.
- **No warning suppression or unsafe shortcuts**: Keep `<Nullable>enable</Nullable>` and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` clean without `!` null-forgiving abuse or suppressed compiler warnings.
- **Direct, factual prose**: Keep docs, comments, and commit messages concise and technical. Avoid filler, marketing language, or decorative emojis.

### 1.4 Test-Driven Development (Red -> Green)
- Develop features and bug fixes using a strict **Red -> Green -> Refactor** TDD loop: write a failing test first (**Red**), implement the minimal code to make it pass (**Green**), then refactor while keeping all tests green.

---

## 2. Repository Structure & Dependency Boundaries

This repository uses a lightweight DDD layout inside a minimal set of physical projects. Dependency direction is **strictly unidirectional** and non-negotiable:

| Project | Target Framework | Allowed Project References | Forbidden References |
| :--- | :--- | :--- | :--- |
| `Gomoku.Core` | `net10.0` | **None** (zero project refs, zero external business NuGet packages) | Any UI, AI, DB, or platform package |
| `Gomoku.Ai` | `net10.0` | `Gomoku.Core` | `Gomoku.Maui`, `Gomoku.Benchmark` |
| `Gomoku.Benchmark` | `net10.0` | `Gomoku.Core`, `Gomoku.Ai` | `Gomoku.Maui`, `Gomoku.Web` |
| `Gomoku.Web` | `net10.0` | `Gomoku.Core`, `Gomoku.Ai` | `Gomoku.Maui`, `Gomoku.Benchmark` |
| `Gomoku.Maui` | `net10.0-android`; `net10.0-windows10.0.19041.0` | `Gomoku.Core`, `Gomoku.Ai` | `Gomoku.Benchmark`, `Gomoku.Web` |
| `Gomoku.Tests` | `net10.0` | `Gomoku.Core`, `Gomoku.Ai`, `Gomoku.Benchmark`, `Gomoku.Web` | `Gomoku.Maui` |
| `native/gomoku-engine` | `C11` (`CMake`) | Standard C11 library only | Managed/.NET runtime or global mutable state |

Inside `Gomoku.Core`:
- `Domain/` (Primitives, Board, Rules): Pure domain logic. Zero threading, zero timers, zero IO, zero UI.
- `Application/` (Controller, Events, Actors/Ports): Orchestration, async state machine, event system, and port interfaces (`IActor`, `ISearchEngine`). May depend on `Domain/`, never the reverse.

---

## 3. Core Runtime Invariants

Violating any invariant below is a critical defect.

### 3.1 Single Mutation Authority & Lifecycle SSOT
- `GameController` is the **sole authority** allowed to mutate `Board`.
- `Board.Status` tracks only natural rule-level outcomes (`Playing`, `BlackWin`, `WhiteWin`, `Draw`).
- `GameController.State` is the **single source of truth (SSOT)** for whether a match is active or terminated (including resignation, timeout, illegal move forfeit, or error termination). UI and hosts must never infer match completion solely from `Board`.

### 3.2 Board Storage Isolation (`17×17` Internal vs `15×15` External)
- `Board` internally uses a contiguous `17×17` sentinel array (`sbyte[289]`, `-1` border sentinel, `0` empty, `1` black, `2` white).
- **The `17×17` layout and internal indices must NEVER leak across layers.**
- `Board.CreateSnapshot()` exports a storage-agnostic `BoardSnapshot` containing a defensive copy `ReadOnlyMemory<byte>` of length `225` (`15×15` row-major, `0/1/2`, no sentinels), `CurrentPlayer`, `MoveCount`, `LastMove` (`Coord?` in `0..14`), and `Rule`.
- `Board.Reset(RuleKind)` must clear only the playable `15×15` interior (or rebuild the `-1` perimeter sentinels). **Never** call bare `Array.Clear(grid)` without restoring sentinels.
- Public `Board` reads/writes must be synchronized (`_syncRoot`) so snapshots cannot tear against concurrent operations.

### 3.3 Rule Evaluation Precedence & Immutability
- Strict precedence: **Five-in-a-row win > Forbidden move (Renju Black) > 225-move Draw**.
- `WinningLine` must be an `ImmutableArray<Coord>` ordered continuously from one endpoint to the other along the winning direction so UI can draw `WinningLine[0] -> WinningLine[^1]` directly.
- Once a match reaches a terminal board state, `PlaceMove` must reject further moves and `Undo` must return `false`.

### 3.4 Controller Concurrency, Timeouts & Generation Commit Points
- External control commands (`Start`, `Reset`, `Undo`, `Resign`, `DisposeAsync`) are serialized; the turn loop must start via `Task.Run(...)` on the ThreadPool, never synchronously inside the command lock or on the caller/UI thread.
- Every turn uses a two-level loop (outer turn loop + inner move-attempt loop). Invalid moves within a turn **must not** re-emit `turn_started` or reset the turn's timeout timer.
- Timeouts are enforced on the `GameController` side (not trusted to `IActor`), and post-return `elapsedMs >= MoveTimeoutMs` is still ruled a timeout loss.
- Every state-mutating commit (`CommitMove`, `CommitFinish`) must validate `_loopGeneration` under lock; stale loops exit silently without emitting events or mutating state.
- `game_shutdown` must be emitted at most once per `sessionId` (idempotent).

### 3.5 `IActor` Five Invariants & Resource Ownership
Every `IActor` implementation (`HumanActor`, `AIActor`, `RemoteActor`) must obey all five invariants:
1. **Stateless per call**: Decide strictly from the provided `BoardSnapshot`. Never assume monotonic board progression (undo/reset do not send rollback notifications to actors).
2. **Read-only snapshot**: Never mutate `snapshot.Cells` (not even via unsafe pointers). The same snapshot is reused across retries within a turn.
3. **Honor `rejectedMoves`**: Non-human actors must exclude every coordinate in `rejectedMoves` from selection.
4. **Cancellation semantics**: When `ct` is canceled, exit promptly and throw `OperationCanceledException` linked to `ct`.
5. **Non-cancellation error propagation**: Never swallow or disguise non-`ct` failures (native load failure, engine error, network disconnect) as cancellation; rethrow so `GameController` terminates safely with `reason: error`.

**Ownership rule ("whoever creates, disposes")**: `GameController` borrows `IActor` instances and **never** disposes them in `DisposeAsync()`. Hosts (UI / Benchmark) own actor and engine lifetimes.

### 3.6 Thread-Agnostic Event System
- `EventSystem` has zero UI framework dependencies.
- Event callbacks may execute on arbitrary threads (caller thread or ThreadPool). UI subscribers are responsible for marshaling updates to the UI thread.
- Hooks (`before_move`, `before_undo`, etc.) must remain lightweight and honor the supplied `CancellationToken`.

### 3.7 Native C11 Engine Isolation
- The C11 engine (`native/gomoku-engine`) compiles with `CMAKE_C_STANDARD 11`, `CMAKE_C_EXTENSIONS OFF`, and default hidden symbol visibility (`CMAKE_C_VISIBILITY_PRESET hidden`). Only `GOMOKU_API` functions are exported.
- All engine state is held behind explicit opaque handles (`create` / `search` / `destroy`). **No global mutable state** (must support multi-instance parallel Benchmark execution).
- Native `search` receives `const uint8_t*` (`225` bytes) and must copy/convert it into its own private workspace before searching.

---

## 4. Tiered Mechanical Quality Gates

Quality gates are tailored to each layer's nature so they catch real defects without inducing AI slop.

### 4.1 Compilation, Formatting & Static Analysis
- **C# / .NET (`net10.0` LTS)**:
  - `Nullable=enable`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`, `Deterministic=true` in root `Directory.Build.props`.
  - Formatting enforced via `.editorconfig` and `dotnet format --verify-no-changes`.
- **C11 (`native/gomoku-engine`)**:
  - GCC/Clang: `-Wall -Wextra -Werror`; MSVC: `/W4 /WX`.
  - Formatting enforced via `clang-format --dry-run --Werror`.
- **Code Duplication**:
  - Automated duplication check in local gate script and CI, failing with non-zero exit code when duplication exceeds the configured threshold.

### 4.2 Tiered Test & Coverage Matrix

| Scope | Mandatory Gate | Rationale |
| :--- | :--- | :--- |
| `Gomoku.Core`<br>`Gomoku.Ai/Managed` | **>= 98% line, >= 95% branch aggregate** (per-file >= 95% / >= 90%; pure DTOs exempt from branch floor) | Pure deterministic logic. High thresholds lock down invariants without inducing coverage-padding tests or test-only hooks. |
| `Gomoku.Ai/Native` | **Integration smoke tests (no coverage gate)** | P/Invoke and `SafeHandle` depend on native loading; forcing unit coverage creates meaningless mocks. |
| `Gomoku.Benchmark`<br>`Gomoku.Web`<br>`Gomoku.Maui` | **No coverage gate (0% mandatory)** | Glue/presentation layer. Write targeted tests for pure ViewState/ViewModel transitions and coordinate math. |
| `native/gomoku-engine` | **CTest + ASan / UBSan** (`-fsanitize=address,undefined`) | In C11 bitboard/search code, out-of-bounds access and undefined behavior are the critical failure modes; sanitizers catch them directly. |

### 4.3 Local & CI Enforcement
- Enable local hooks once after clone: `git config core.hooksPath .githooks` (`pre-commit` runs `scripts/check_docs_i18n.py`; `commit-msg` enforces Conventional Commits).
- `python scripts/check_docs_i18n.py` runs in both `pre-commit` and `.github/workflows/ci.yml`.
- Once the walking skeleton lands, `scripts/verify.py` and `scripts/check_version.py` enforce full build/test/coverage and release version parity.

---

## 5. Git & Workflow Conventions

- **Branching**: `main` must always build cleanly and pass all gates. Use short-lived branches (`feat/<name>`, `fix/<name>`, `docs/<name>`). Never force-push to `main`.
- **Atomic Commits**: Every commit MUST be a single, self-contained logical change that builds and passes all gates on its own. Never bundle unrelated features, fixes, or refactors into one commit.
- **Conventional Commits**: `<type>(<scope>): <summary>`
  - Allowed types: `feat`, `fix`, `refactor`, `perf`, `test`, `docs`, `ci`, `chore`, `build`.
  - Example: `feat(core): implement 17x17 sentinel Board and FreestyleRuleEngine`.
- **Secrets & Binaries**: Never commit keystores (`*.keystore`, `*.jks`, `*.pfx`, `*.p12`), `.env` files, or compiled native binaries (`*.dll`, `*.so`).
- **Pre-commit Rule**: Before committing any code change, run the full local verification gate and confirm exit code `0`.
