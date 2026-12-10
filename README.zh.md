# Gomoku（五子棋）

[English](./README.md) | [中文](./README.zh.md)

一个高解耦、跨平台的五子棋（含连珠禁手扩展）系统，聚焦确定性规则裁决、多算法 AI 基准评测（Benchmark）与高性能原生 C11 搜索引擎。

## 项目概览

- **核心逻辑层（`Gomoku.Core`）**：纯 `.NET 10`（LTS）类库，零 UI、零 IO、零平台依赖。实现内部 `17×17` 哨兵棋盘、存储无关 `15×15` 只读快照、可插拔 `IRuleEngine`（`Freestyle` / `Standard` / `Renju`）、三层事件系统、`GameController` 状态机以及统一 `IActor` 抽象。
- **AI 与互操作层（`Gomoku.Ai`）**：包含托管 C# 基线算法（`Random`、`Greedy`）以及面向原生 C11 引擎的 `LibraryImport` P/Invoke 绑定层。
- **原生引擎层（`native/gomoku-engine`）**：纯 C11 + CMake 动态库，编译为 `gomoku_engine.dll`（Windows）与 `libgomoku_engine.so`（Android `arm64-v8a`），通过显式句柄 C ABI 导出，无全局可变状态。
- **无头基准测试（`Gomoku.Benchmark`）**：多核无界面对弈评测 CLI，支持对抗赛与循环赛统计。
- **UI 宿主（`Gomoku.Maui`）**：`.NET MAUI` 客户端（Android 为主目标，支持 Windows 本地调试），仅消费 `GameController` 只读事件流。

## 系统架构

模块依赖方向严格单向受控：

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

## 技术基线

| 组件 | 基线 |
| :--- | :--- |
| 托管运行时 | `.NET 10`（LTS，通过 `global.json` 锁定） |
| 原生引擎 | `C11`（`CMAKE_C_EXTENSIONS OFF`）+ `CMake >= 3.21` |
| 测试体系 | `xUnit`、`coverlet.collector`、`CTest` + `ASan` / `UBSan` |
| 版本规范 | Semantic Versioning 2.0.0（根目录 `Directory.Build.props` 为唯一版本源） |
| 提交规范 | Conventional Commits（`<type>(<scope>): <summary>`） |

## 工程治理

所有人类贡献者与 AI Agent 均须遵守 [AGENTS.md](./AGENTS.md)（已通过符号链接映射为 [CLAUDE.md](./CLAUDE.md)）。

核心原则：
- **机械门禁优于文字规范**：每一条可被机器检查的约定都必须配以返回非零退出码的自动化检查与 CI 门禁。
- **不变量先于实现**：在编写功能代码前先锁定模块边界、并发语义与数据所有权。
- **分层验证**：确定性核心逻辑（`Gomoku.Core`、`Gomoku.Ai/Managed`）强制每文件 100%（行 + 分支）覆盖率；原生互操作采用集成冒烟测试；C11 引擎采用 `ASan/UBSan`；UI 与 CLI 胶水层不设硬性覆盖率门禁，杜绝凑数测试。

## 本地开发初始化

克隆仓库后，执行一次以下命令启用受版本控制的本地 Git Hooks：

```bash
git config core.hooksPath .githooks
```

启用后将自动生效：
- `pre-commit`：执行 `python scripts/check_docs_i18n.py` 与 `python scripts/check_architecture.py`，拦截未同步的双语文档、失效的相对链接/锚点、超长的 `AGENTS.md` 以及架构边界/反绕过违规。
- `commit-msg`：强制校验 Conventional Commits 提交格式（`<type>(<scope>): <summary>`）。

提交代码前运行全部本地机械质量门禁：

```bash
python scripts/verify.py
```

## 项目状态

仓库已完成基础身份、工程不变量、机械质量门禁、行走骨架（`Gomoku.Core`、`Gomoku.Ai`、`Gomoku.Tests`、`native/gomoku-engine`）以及完整设计规格文档（见 [docs/design.md](./docs/design.md)）的初始化。

## 开源协议

[MIT](./LICENSE)
