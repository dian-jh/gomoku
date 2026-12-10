# 工程结构、版本号与 CI/CD 部署规格

## 1. 架构分层策略（轻量 DDD 与演进式扩展）

### 1.1 关于数据库与 DDD 的决策定案

1. **MVP 阶段（`v0.1.0`）不建数据库、不设空仓储（Repository）**：
   - 单机对弈（人机 / 双人）与控制台 Benchmark 均属于无状态即时对局，MVP 阶段没有必须持久化到关系型数据库的业务实体。
   - 严禁为了形式上的“完整 DDD”提前引入 EF Core、建空表或堆砌无调用方的 `IRepository` 空壳，避免在核心链路未闭环前引入无谓的迁移、打包与测试复杂度。
2. **采用“物理项目精简 + 内部逻辑按 DDD 分层”**：
   - 保持 `.csproj` 数量精简（高内聚、编译快、依赖关系一目了然），在 `Gomoku.Core` 内部按 DDD 职责划分为 `Domain` 与 `Application` 两层，严格遵守依赖倒置与领域纯净性：
     - **`Domain`（领域层）**：纯规则、值对象与聚合根，零 UI、零线程调度、零 IO 依赖。
     - **`Application`（应用层）**：对局用例编排、异步状态机、事件系统与对外抽象端口（`IActor`、`ISearchEngine`）。
     - **`Infrastructure`（基础设施层，按需承载）**：托管/原生 AI 引擎适配器落在 `Gomoku.Ai`；未来需要本地棋谱/战绩落盘时，再在 `Application/Ports` 定义 `IMatchRecordRepository` 并新增 `Gomoku.Infrastructure`（如 SQLite 实现）挂接 `game_shutdown` 钩子，无需修改 `Domain` 与 `GameController`。
     - **`Presentation / Host`（表现层与宿主）**：`Gomoku.Maui`（移动端 UI）、`Gomoku.Benchmark`（无头评测 CLI）。
3. **未来远程玩家 PK（服务端）演进边界**：
   - 远程联机时的用户表、房间表、Elo 排行榜与历史棋谱属于**独立服务端项目**（未来可新增 `src/Gomoku.Server`，例如 ASP.NET Core + SignalR + PostgreSQL/SQLite），客户端 App 不直连远程数据库。
   - 服务端可直接引用 `Gomoku.Core` 复用 `Board` 与 `IRuleEngine` 做权威裁决与防作弊校验；客户端仅需实现预留的 `RemoteActor` 即可接入。

---

## 2. Monorepo 代码仓库布局

采用单仓库（Monorepo）统一管理 C# 解决方案、C11 原生算法库、规格文档与 CI/CD 流水线，确保跨语言接口、版本号与发布产物严格同步。

```text
gomoku/
├── .github/
│   └── workflows/
│       ├── ci.yml                      # PR / main 分支自动校验与测试
│       └── release.yml                 # 推送 v*.*.* Tag 自动编译原生库、打包 APK 与发布 Release
├── docs/                               # 全部规格与设计文档（自现有 gomoku/*.md 迁入）
│   ├── README.md
│   ├── agent.md
│   ├── design.md
│   ├── event-system.md
│   ├── game-controller.md
│   ├── actor.md
│   ├── UI.md
│   ├── engineering-and-release.md
│   ├── benchmark-and-test.md           # 待建
│   └── ai-algorithms.md                # 待建（算法阶段补齐）
├── src/
│   ├── Gomoku.Core/                    # 纯 .NET 类库（零外部依赖，DDD 逻辑分层）
│   │   ├── Domain/
│   │   │   ├── Primitives/             # Coord, MoveResult, RuleKind, BoardStatus
│   │   │   ├── Board/                  # Board (17x17 哨兵), BoardSnapshot (15x15)
│   │   │   └── Rules/                  # IRuleEngine, RuleEvalResult, FreestyleRuleEngine
│   │   └── Application/
│   │       ├── Actors/                 # IActor, ActorType, ActorDescriptor, HumanActor, AIActor, ISearchEngine, SearchProgress
│   │       ├── Controller/             # GameController, ControllerState, MatchConfig, MatchSummary, GameEndInfo, ControllerStateSnapshot
│   │       └── Events/                 # EventSystem, GameEvent 及子类, HookContext, HookResult, ICustomEventBus, EventChannel<T>
│   ├── Gomoku.Ai/                      # AI 策略实现与 C11 P/Invoke 适配层
│   │   ├── Managed/                    # 纯 C# 基线算法（RandomSearchEngine, GreedySearchEngine）
│   │   ├── Native/                     # C11 ABI 绑定（NativeMethods, EngineSafeHandle, NativeSearchEngine）
│   │   └── EngineRegistry.cs           # 统一引擎工厂与名称注册表（供 Benchmark 与 MAUI 共用）
│   ├── Gomoku.Benchmark/               # 无头控制台 Benchmark CLI
│   │   ├── Program.cs                  # 参数解析与入口
│   │   ├── Runners/                    # 对抗赛 / 循环赛并发调度器
│   │   ├── Openings/                   # 内置标准开局手顺与自定义开局加载器
│   │   └── Reporting/                  # 控制台表格、Markdown、CSV/JSON 导出器
│   └── Gomoku.Maui/                    # .NET MAUI 应用（Android 主目标 + Windows 本地调试）
│       ├── ViewModels/                 # ViewState（订阅 GameController 事件、维护只读视图状态）
│       ├── Rendering/                  # BoardDrawable（GraphicsView 5 层绘制）与坐标/触控换算器
│       ├── Views/                      # 主对弈页、新局配置面板、终局结果提示
│       └── Platforms/
│           ├── Android/                # AndroidManifest, Libs/arm64-v8a/libgomoku_engine.so
│           └── Windows/
├── native/
│   └── gomoku-engine/                  # C11 原生高性能算法库（CMake 构建，算法阶段正式填充）
│       ├── CMakeLists.txt              # CMake 构建定义（STATIC 核心库 + SHARED 动态库 + CTest）
│       ├── include/
│       │   └── gomoku_engine.h         # 公开 C ABI 头文件（GOMOKU_API 宏与显式句柄接口）
│       ├── src/
│       │   ├── api.c                   # C ABI 导出实现（create / search / destroy）
│       │   └── engine/                 # 私有工作区、评估函数、Alpha-Beta / TT / VCF 等
│       └── tests/                      # C 侧单元测试（CTest 驱动，CI 开启 ASan + UBSan）
├── tests/
│   └── Gomoku.Tests/                   # xUnit 单元测试 + 并发竞态测试 + P/Invoke 集成测试
│       ├── Domain/                     # Board, FreestyleRuleEngine 边界用例
│       ├── Events/                     # EventSystem 订阅、钩子短路、重连恢复用例
│       ├── Controller/                 # 状态机、悔棋两阶段复核、超时、取消、RunMatch 用例
│       ├── Actors/                     # HumanActor 并发、AIActor 门闩与销毁用例
│       └── Native/                     # C11 P/Invoke 冒烟、取消、多实例并行测试（条件启用）
├── scripts/
│   ├── verify.py                       # 一键顺序执行全部本地机械质量门禁（文档、架构、格式、编译、测试、覆盖率、C11）
│   ├── check_docs_i18n.py              # 校验双语三件套、标题对齐、相对链接/锚点与 AGENTS.md 预算
│   ├── check_architecture.py           # 校验项目依赖边界、Domain 纯度与反门禁绕过规则
│   ├── check_coverage.py               # 校验 Core 与 Managed AI 每文件 100%（行 + 分支）覆盖率
│   ├── build_native.py                 # 一键调用 CMake 编译 C11 原生库（Windows .dll / Android .so）并拷贝至目标目录（待建）
│   └── check_version.py                # 校验 Git Tag、Directory.Build.props、CMakeLists.txt 与 CHANGELOG 一致性（待建）
├── Directory.Build.props               # 解决方案级统一版本与编译规范
├── Gomoku.sln
├── .gitignore
├── CHANGELOG.md
└── README.md
```

---

## 3. 项目依赖矩阵与技术基线

### 3.1 单向依赖约束

| 项目 | 目标框架（TFM） | 允许引用的项目 | 禁止引用 |
| :--- | :--- | :--- | :--- |
| `Gomoku.Core` | `net9.0` | 无（**零项目依赖、零 NuGet 业务依赖**） | 任何 UI、AI、数据库或平台包 |
| `Gomoku.Ai` | `net9.0` | `Gomoku.Core` | `Gomoku.Maui`、`Gomoku.Benchmark` |
| `Gomoku.Benchmark` | `net9.0` | `Gomoku.Core`、`Gomoku.Ai` | `Gomoku.Maui` |
| `Gomoku.Maui` | `net9.0-android`; `net9.0-windows10.0.19041.0` | `Gomoku.Core`、`Gomoku.Ai` | `Gomoku.Benchmark` |
| `Gomoku.Tests` | `net9.0` | `Gomoku.Core`、`Gomoku.Ai`、`Gomoku.Benchmark` | `Gomoku.Maui`（UI 逻辑测纯 ViewModel/坐标换算类，避免测试依赖 MAUI 运行时） |

> **TFM 说明**：若本机安装的是 `.NET 8.0` LTS 而非 `.NET 9.0`，只需统一将上表 `net9.0` 调整为 `net8.0` 即可，业务代码不依赖 `.NET 9` 专有破坏性特性。正式建库前通过 `dotnet --list-sdks` 确认并锁定单一主版本（可通过根目录 `global.json` 固定 SDK 版本）。

**项目依赖与原生构建产物集成图**：

```text
           [Gomoku.Maui]                   [Gomoku.Benchmark]        [Gomoku.Tests]
         (Android / Windows)                  (Console CLI)          (xUnit + Native)
            /           \                     /           \            /     |     \
           v             v                   v             v          v      |      v
           |       +--------------------------------------------------+      |
           |       |                    Gomoku.Ai                     |<-----+
           |       |  Managed (C# 基线)  |  Native (LibraryImport)    |
           |       +------------------------+-------------------------+
           |                                |
           v                                v
   +------------------------------------------------+
   |                   Gomoku.Core                  |   (零外部依赖: Domain + Application)
   +------------------------------------------------+

================================= 原生构建集成边界 =================================

   [native/gomoku-engine (C11 + CMake)]
       ├── MSVC / Clang (Win x64) ────► gomoku_engine.dll
       │                                  └─► src/Gomoku.Ai/runtimes/win-x64/native/
       │                                      (Benchmark / Tests / MAUI Windows 自动复制)
       └── Android NDK (arm64-v8a) ───► libgomoku_engine.so
                                          └─► src/Gomoku.Maui/Platforms/Android/Libs/arm64-v8a/
                                              (AndroidNativeLibrary 自动打入 APK)
```

### 3.2 `Directory.Build.props` 统一编译规范

根目录 `Directory.Build.props` 集中管控全解决方案版本与代码质量门禁，各子项目 `.csproj` 不再重复声明版本号：

```xml
<Project>
  <PropertyGroup>
    <!-- 统一版本号（唯一版本源） -->
    <VersionPrefix>0.1.0</VersionPrefix>
    <AndroidVersionCode>1</AndroidVersionCode>

    <!-- 严格编译质量门禁 -->
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
    <Deterministic>true</Deterministic>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest</AnalysisLevel>
  </PropertyGroup>
</Project>
```

在 `Gomoku.Maui.csproj` 中直接复用上述属性：

```xml
<PropertyGroup>
  <ApplicationDisplayVersion>$(VersionPrefix)</ApplicationDisplayVersion>
  <ApplicationVersion>$(AndroidVersionCode)</ApplicationVersion>
</PropertyGroup>
```

### 3.3 测试与基础依赖选型

| 用途 | 选型 | 说明 |
| :--- | :--- | :--- |
| 单元测试框架 | `xUnit` + `Microsoft.NET.Test.Sdk` | .NET 生态标准，天然支持并行测试与 `IAsyncLifetime` |
| 代码覆盖率 | `coverlet.collector` | CI 自动采集核心层覆盖率报告 |
| CLI 参数解析 | `System.CommandLine` 或轻量自定义解析 | `Gomoku.Benchmark` 命令行参数解析与 `--help` 生成 |
| C11 原生工具链 | `CMake` (>= 3.21) + `Ninja` + `MSVC/Clang/GCC` + `Android NDK` | CMake 统一跨平台构建；Android NDK 工具链文件（`android.toolchain.cmake`）交叉编译 `arm64-v8a` `.so` |
| C 内存安全检测 | `ASan` + `UBSan`（Linux CI）+ `CTest` | 在 CI 中对 C 核心库强制开启 AddressSanitizer 与 UndefinedBehaviorSanitizer，拦截越界与未定义行为 |

---

## 4. C11 原生库构建与产物集成规范

虽然算法逻辑在后期补齐，但原生库目录、CMake 构建约定与符号导出规范在 `v0.1.0` 即锁定，确保后期接入零结构调整：

1. **CMake 目标拆分**（`native/gomoku-engine/CMakeLists.txt`）：
   - `gomoku_engine_core`（`STATIC` 库）：承载核心棋盘、评估与搜索算法实现，供动态库链接与 `CTest` 单元测试直接链接测试。
   - `gomoku_engine`（`SHARED` 动态库）：链接 `gomoku_engine_core` 并仅编译 `src/api.c`，导出标准 C ABI 供 C# P/Invoke 加载。
2. **C 标准、编译门禁与符号可见性**：
   - 语言标准固定为 **C11**（`set(CMAKE_C_STANDARD 11)`、`set(CMAKE_C_STANDARD_REQUIRED ON)`、`set(CMAKE_C_EXTENSIONS OFF)`）。
   - 严格警告门禁：GCC/Clang 开启 `-Wall -Wextra -Werror`；MSVC 开启 `/W4 /WX`。Release 优化级别为 `-O3` / `/O2`。
   - 默认隐藏内部符号（`set(CMAKE_C_VISIBILITY_PRESET hidden)`），仅在 `include/gomoku_engine.h` 中通过 `GOMOKU_API` 宏显式导出公开 C ABI 函数：
     ```c
     #if defined(_WIN32)
       #if defined(GOMOKU_ENGINE_EXPORTS)
         #define GOMOKU_API __declspec(dllexport)
       #else
         #define GOMOKU_API __declspec(dllimport)
       #endif
     #else
       #define GOMOKU_API __attribute__((visibility("default")))
     #endif
     ```
3. **动态库统一命名**：
   - C# 侧 `[LibraryImport("gomoku_engine")]` 统一使用无前后缀逻辑名 `gomoku_engine`，.NET 运行时按平台自动映射：
     - Windows：`gomoku_engine.dll`（CMake 在 Windows 目标下强制设置 `PREFIX ""`，避免 MinGW 工具链生成 `libgomoku_engine.dll`）。
     - Android：`libgomoku_engine.so`（CMake 默认 Unix 前缀 `lib`）。
4. **产物放置与打包规则**：
   - Windows x64：`src/Gomoku.Ai/runtimes/win-x64/native/gomoku_engine.dll`（设置为 `CopyToOutputDirectory=PreserveNewest`，Benchmark、Tests 与 MAUI Windows 自动复制）。
   - Android ARM64：`src/Gomoku.Maui/Platforms/Android/Libs/arm64-v8a/libgomoku_engine.so`（在 `Gomoku.Maui.csproj` 中通过 `<AndroidNativeLibrary Include="Platforms\Android\Libs\**\*.so" />` 自动打入 APK 的 `lib/arm64-v8a/`）。
   - **Git 忽略规则**：编译产出的 `.dll` / `.so` 及 CMake 构建目录（`native/gomoku-engine/build*/`）**不提交到 Git 仓库**，统一由本地脚本 `scripts/build_native.py` 或 CI 流水线在构建阶段生成。
5. **本地构建脚本 `scripts/build_native.py` 参数契约**：
   - `--target`: `windows` | `android` | `all`（默认 `windows`）
   - `--profile`: `debug` | `release`（默认 `release`，映射为 CMake `Debug` / `Release`）
   - Android 交叉编译通过环境变量 `ANDROID_NDK_HOME` 调用 CMake 工具链文件：
     `-DCMAKE_TOOLCHAIN_FILE="$ANDROID_NDK_HOME/build/cmake/android.toolchain.cmake" -DANDROID_ABI=arm64-v8a -DANDROID_PLATFORM=android-24`
   - 执行失败时立即返回非零退出码（`exit != 0`）。

---

## 5. 版本号管理规范（SemVer 2.0.0）

### 5.1 版本号规则

遵循语义化版本 **`MAJOR.MINOR.PATCH`**（如 `0.1.0`）：

| 版本段 | 递增条件 | 示例 |
| :--- | :--- | :--- |
| **`MAJOR`**（主版本） | `1.0.0` 正式版发布；或后续引入破坏性公共 API / 协议变更 | `0.3.0` → `1.0.0` |
| **`MINOR`**（次版本） | 向下兼容的新功能或里程碑（如新增 Renju 规则、接入 C11 原生算法、新增 VCF） | `0.1.0` → `0.2.0` |
| **`PATCH`**（修订号） | 向下兼容的 Bug 修复、性能小优化或文档修订 | `0.1.0` → `0.1.1` |

- **Android `AndroidVersionCode`**：单调递增正整数（`1, 2, 3, ...`），每次发版必须 `+1`（Android 系统要求覆盖安装或商店升级时 `versionCode` 严格递增）。
- **预发布版本**（可选）：正式发版前的测试包使用 `0.2.0-rc.1`（对应 Git Tag `v0.2.0-rc.1`）。

### 5.2 版本一致性校验（`scripts/check_version.py`）

为了杜绝“Tag 打了 `v0.2.0` 但 APK 里还写着 `0.1.0`”的常见发版事故，CI 发布流水线强制运行 `scripts/check_version.py`，校验以下 4 处严格一致：
1. Git Tag 去掉前缀 `v` 后的版本号（如 `v0.1.0` → `0.1.0`）；
2. `Directory.Build.props` 中的 `<VersionPrefix>`；
3. 若存在 `native/gomoku-engine/CMakeLists.txt`，其 `project(gomoku_engine VERSION X.Y.Z LANGUAGES C)` 中的 `VERSION` 字段；
4. `CHANGELOG.md` 中存在对应的 `## [0.1.0]` 章节且非空。

任一项不匹配则校验脚本返回非零退出码并立即中止发版。

---

## 6. Git 工作流、提交规范与发版操作

### 6.1 分支策略（轻量主干开发）

| 分支 | 定位 | 约束 |
| :--- | :--- | :--- |
| `main` | 永远保持**可编译、测试全绿**的主干分支 | 禁止直接强制推送（force-push）；通过 PR 或本地验证全绿后合并 |
| `feat/<name>` | 新功能开发分支（如 `feat/core-board`、`feat/c-ab`） | 开发完成并跑通测试后合并回 `main` 并删除 |
| `fix/<name>` | 缺陷修复分支（如 `fix/undo-toctou`） | 必须补充对应的回归单元测试 |
| `docs/<name>` | 纯文档修订分支 | 不影响代码构建 |

### 6.2 Conventional Commits 提交规范

统一使用 `<type>(<scope>): <summary>` 格式，便于回溯历史与自动整理 `CHANGELOG.md`：

- `feat`: 新功能（例：`feat(core): implement 17x17 sentinel Board and FreestyleRuleEngine`）
- `fix`: 缺陷修复（例：`fix(controller): prevent timeout reset on invalid human move`）
- `refactor`: 重构（不改变外部行为）
- `perf`: 性能优化（如算法剪枝、位棋盘优化）
- `test`: 补充或调整测试
- `docs`: 文档更新
- `ci` / `chore`: CI 流水线、构建脚本、版本号升级（例：`chore(release): bump version to 0.1.0`）

### 6.3 `CHANGELOG.md` 规范（Keep a Changelog）

```markdown
# Changelog

All notable changes to this project will be documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.1.0] - YYYY-MM-DD
### Added
- `Gomoku.Core`: 17x17 棋盘、Freestyle 规则引擎、三层事件系统、GameController 与 Actor 层。
- `Gomoku.Benchmark`: 无头多核对抗赛与循环赛控制台工具。
- `Gomoku.Maui`: 15x15 棋盘渲染、直接落子与预览确认双触控模式。
```

### 6.4 标准发版步骤（Release Runbook）

1. 在 `main` 上确认所有功能已合并且本地 `dotnet test`（及原生侧 `ctest`）全绿。
2. 更新 `Directory.Build.props` 中的 `<VersionPrefix>` 与 `<AndroidVersionCode>`（`+1`），同步更新 `native/gomoku-engine/CMakeLists.txt` 中的 `project(... VERSION X.Y.Z)`（如有）。
3. 将 `CHANGELOG.md` 中 `[Unreleased]` 的条目归档至 `## [X.Y.Z] - YYYY-MM-DD`。
4. 提交变更：`git commit -m "chore(release): bump version to X.Y.Z"` 并推送到 `main`。
5. 创建附注标签并推送：`git tag -a vX.Y.Z -m "Release vX.Y.Z"` && `git push origin vX.Y.Z`。
6. GitHub Actions `release.yml` 自动执行校验、编译、测试、打包并发布 GitHub Release。

---

## 7. CI/CD 流水线规格（GitHub Actions）

### 7.1 持续集成：`.github/workflows/ci.yml`

- **触发条件**：`push` 到 `main` 分支、或针对 `main` 的 `pull_request`（仅改 `docs/**` 或 `*.md` 时可跳过重型构建，或保留快速校验）。
- **Job 清单**：

| Job | 运行环境 | 执行步骤 | 门禁要求 |
| :--- | :--- | :--- | :--- |
| `dotnet-ci` | `ubuntu-latest` 或 `windows-latest` | 1. Checkout & Setup .NET SDK<br>2. `dotnet restore`<br>3. `dotnet build src/Gomoku.Core src/Gomoku.Ai src/Gomoku.Benchmark tests/Gomoku.Tests -c Release --no-restore`<br>4. `dotnet test tests/Gomoku.Tests -c Release --no-build --collect:"XPlat Code Coverage"` | 零编译警告、单元测试 100% 通过 |
| `c-native-ci`（`native/gomoku-engine/CMakeLists.txt` 存在时执行） | `ubuntu-latest` | 1. Checkout & Setup CMake / Ninja / Clang<br>2. `clang-format --dry-run --Werror` 格式校验<br>3. CMake Debug + `ASan/UBSan` 构建并运行 `ctest --output-on-failure`<br>4. CMake Release (`-O3 -Wall -Wextra -Werror`) 构建动态库并验证符号导出 | 格式合规、零编译警告、ASan/UBSan 零内存错误、CTest 100% 通过 |

### 7.2 持续发布：`.github/workflows/release.yml`

- **触发条件**：推送匹配 `v*.*.*` 的 Git Tag。
- **Job 编排（有向无环图）**：

```text
                     +----------------------------------+
                     |          verify-version          |
                     |  校验 Tag / props / CMake / Log  |
                     +-----------------+----------------+
                                       |
               +-----------------------+-----------------------+
               | (存在 CMakeLists.txt 时并行触发)               |
               v                                               v
+------------------------------+                +------------------------------+
|     build-native-windows     |                |     build-native-android     |
|   CMake + MSVC (Win x64)     |                |  CMake + Android NDK (arm64) |
|   产出 gomoku_engine.dll     |                |  产出 libgomoku_engine.so    |
+--------------+---------------+                +--------------+---------------+
               |                                               |
               +-----------------------+-----------------------+
                                       v
                     +----------------------------------+
                     |         test-and-package         |
                     |  - 注入 .dll/.so 并全量 dotnet test |
                     |  - publish Gomoku.Benchmark zip  |
                     |  - publish Gomoku.Maui APK       |
                     +-----------------+----------------+
                                       |
                                       v
                     +----------------------------------+
                     |          github-release          |
                     |  - 提取 CHANGELOG.md 变更说明    |
                     |  - 生成 SHA256SUMS.txt           |
                     |  - 上传 APK / Benchmark zip      |
                     +----------------------------------+
```

### 7.3 Android 签名与密钥安全规范

1. **严禁密钥入库**：`.gitignore` 必须包含 `*.keystore`、`*.jks`、`*.pfx`、`*.p12`、`*.env`。
2. **分阶段签名策略**：
   - **`v0.1.0` ~ `v0.x.y`（内部体验/测试版）**：若未配置签名密钥，CI 允许输出已对齐的 Ad-hoc/Debug 签名 APK（文件名显式标注 `-unsigned` 或 `-debug`），便于直接安装到自己手机体验；一旦配置密钥即自动切换正式签名。
   - **`v1.0.0+`（正式版）**：通过 GitHub Repository Secrets 注入 4 个机密变量：
     - `ANDROID_KEYSTORE_BASE64`（`.keystore` 文件的 Base64 编码）
     - `ANDROID_KEYSTORE_PASS`
     - `ANDROID_KEY_ALIAS`
     - `ANDROID_KEY_PASS`
   - CI 在构建步将 Base64 解码到临时路径传入 MSBuild 参数（`-p:AndroidKeyStore=true` 等），Job 结束后临时工作区自动销毁。

---

## 8. 跨文档对齐说明

随着技术栈与工程体系定案，全项目文档统一按以下规范对齐：
1. **原生 AI 引擎语言**：全项目正式确定为 **C11（CMake 构建）**，编译为 Windows `gomoku_engine.dll` 与 Android `libgomoku_engine.so`，由 C# 通过标准 C ABI + `[LibraryImport("gomoku_engine")]` 调用，跨层 `BoardSnapshot`（15×15 `byte[225]`）协议保持不变。
2. **文档文件名映射**：[design.md](./design.md) 第 3.2 节引用的 `ui-spec.md` 对应 [UI.md](./UI.md)；[game-controller.md](./game-controller.md) 第 8 节引用的 `actor-and-interop.md` 对应 [actor.md](./actor.md)。
