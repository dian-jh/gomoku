# 五子棋项目架构与详细设计文档

## 1. 项目目标与技术栈

- **核心目标**：构建一个高解耦、跨平台、支持多算法基准测试（Benchmark）的五子棋系统。
- **技术选型**：
  - **核心逻辑层（Core / Controller / Actor）**：C#（.NET 类库），零 UI 依赖，可同时被移动端、Web 端与控制台 Benchmark 复用。
  - **UI 表现层**：目标平台为 **.NET MAUI（Android）**；开发初期可先接轻量 Web UI（如 Blazor Server）验证全流程，后期无痛切换为 MAUI 原生渲染。
  - **AI 计算引擎**：C 语言（C11 + CMake）实现核心搜索与评估算法，编译为原生动态库（Windows `gomoku_engine.dll` / Android `libgomoku_engine.so`），由 C# 通过 P/Invoke（`LibraryImport`）跨语言调用。
  - **基准测试（Benchmark）**：.NET 控制台程序，无界面批量调度多组 AI 算法对弈，统计胜率、耗时与搜索性能。

---

## 2. 系统分层架构

系统划分为 4 个核心职责层与 1 个原生计算层，依赖方向严格单向受控：

```text
+-----------------------------------------------------------------------------+
|                        Presentation / Host 层                               |
|  +---------------------------------+   +---------------------------------+  |
|  |       UI / View (MAUI / Web)    |   |    Benchmark CLI (无头评测)      |  |
|  |   ViewState + 5层画布 + 触控输入 |   |  多核对抗赛 / 循环赛 / 报表导出  |  |
|  +--------+------------------+-----+   +----------------+----------------+  |
+-----------|------------------|--------------------------|-------------------+
            | 推送人类点击      | 订阅只读流 / 发起控制指令 | RunMatchToCompletionAsync
            | TrySubmitMove    v                          v
            |        +--------------------------------------------------------+
            |        |           GameController 层 (裁判 & 调度中枢)           |
            |        |   状态机 | 回合主循环 | 超时裁决 | 悔棋策略 | 防重入     |
            |        |   +------------------------------------------------+   |
            |        |   | EventSystem: subscribe | on(hooks) | events    |   |
            |        |   +------------------------------------------------+   |
            |        +--------------+--------------------------+--------------+
            |                       | 写盘 / 查询 / 导出快照    | 统一异步 Pull
            |                       v                          v
            |        +-----------------------------+  +-----------------------+
            |        |       Board & Rule 层       |  |       Actor 层        |
            |        |  17×17 哨兵棋盘 (Domain)    |  |  统一 IActor 接口     |
            |        |  IRuleEngine 规则策略       |  |  - HumanActor  <------+
            |        |  BoardSnapshot (15×15 只读) |  |  - RemoteActor (预留) |
            |        |  (零 UI / 零 AI 依赖)       |  |  - AIActor (调度壳)   |
            |        +-----------------------------+  +-----------+-----------+
            |                                                     | 组合 (策略模式)
            |                                                     v
            |                                         +-----------------------+
            |                                         |  ISearchEngine 插槽   |
            |                                         |  - C# 基线算法 (MVP)  |
            |                                         |  - NativeSearchEngine |
            |                                         +-----------+-----------+
            |                                                     | P/Invoke (LibraryImport)
            |                                                     | const uint8_t[225] + cancelFlag
            |                                                     v
            |                                         +-----------------------+
            |                                         |   C11 原生算法引擎     |
            |                                         |  gomoku_engine        |
            |                                         |  (.dll / .so, CMake)  |
            |                                         |  私有位棋盘/搜索/算杀  |
            |                                         +-----------------------+
```

- **Presentation / Host 层**：包括 UI 表现层（纯视图与交互，不含任何游戏规则与胜负判定）与无头 `Benchmark CLI`（多核并发调度对局评测），统一驱动 `GameController`。
- **GameController 层**：唯一有权修改 `Board` 的调度中心，内置三层 `EventSystem`（只读事件流 `subscribe`、生命周期拦截钩子 `on`、跨模块总线 `events`），不关心对弈双方是人还是 AI。
- **Board & Rule 层**：纯领域数据与规则状态机，对外屏蔽 `17×17` 哨兵存储结构，通过标准 `15×15` 只读快照 `BoardSnapshot` 跨层传输。
- **Actor & ISearchEngine 层**：通过适配器模式与策略模式，将人类、AI、网络对手统一为异步 `IActor` 接口；`AIActor` 通过语言无关的 `ISearchEngine` 插槽隔离托管 C# 基线算法与原生 C11 引擎适配器。
- **C11 原生算法引擎层**：独立于 .NET 的纯 C11 动态库（`gomoku_engine.dll` / `libgomoku_engine.so`），通过标准 C ABI 导出显式上下文句柄接口，内部独占私有工作区（如 4 方向位棋盘、置换表、Alpha-Beta / VCF / VCT 搜索），不共享全局可变状态。

---

## 3. UI 渲染与坐标映射规范

### 3.1 棋盘几何比例

采用 15×15 标准棋盘（15 条横线、15 条纵线，共 225 个落子交叉点）。以单格间距 $U$ 为基准单元，留白 $P$ 默认取 $1U$，所有元素按比例缩放以适配不同分辨率：

| 视觉元素 | 比例（以 $U$ 为基准） | 说明 |
| :--- | :--- | :--- |
| 单格宽高 | `1.0` | 基准单元 $U$ |
| 纯网格总边长 | `14.0` | 15 条线构成 14 个间隔 |
| 单边留白 $P$ | `0.8 ~ 1.0` | 默认 `1.0` |
| 棋盘外盘总边长 | `15.6 ~ 16.0` | `14 + 2P` |
| 棋子直径 | `0.90 ~ 0.92` | 留出微小缝隙避免视觉粘连 |
| 星位直径 | `0.20 ~ 0.22` | 天元 `(7,7)` 及四星 `(3,3),(3,11),(11,3),(11,11)` |
| 网格线粗细 | `0.025 ~ 0.03` | — |

### 3.2 坐标映射与防误触

- **坐标空间约定**：`U`、`P`、触控坐标必须处于同一坐标空间（MAUI 统一使用与设备无关单位 DIP，不混用物理像素）。棋盘外盘在画布中的左上角偏移记为 $(O_x, O_y)$（棋盘在非正方形视图中居中时不为 0）。

- **逻辑坐标 `(row, col)` → 画布中心点 `(px, py)`**：

$$
\text{px} = O_x + P + \text{col} \times U, \qquad \text{py} = O_y + P + \text{row} \times U
$$

- **触控坐标 `(touchX, touchY)` → 逻辑坐标 `(row, col)`**：

$$
\text{col} = \text{round}\left(\frac{\text{touchX} - O_x - P}{U}\right), \qquad \text{row} = \text{round}\left(\frac{\text{touchY} - O_y - P}{U}\right)
$$

- **防误触与越界过滤**：
  1. 计算得到的 `row`、`col` 必须满足 `0 <= row < 15` 且 `0 <= col < 15`。
  2. 点击点与最近交叉点中心 `(px, py)` 的欧氏距离平方需满足 $(\text{touchX} - \text{px})^2 + (\text{touchY} - \text{py})^2 \le (0.45 U)^2$（避免开方运算），否则视为无效点击。
  3. 移动端触控尺寸提示：360dp 宽屏幕上 $U \approx 22\text{dp}$，$0.45U$ 判定半径远小于 48dp 推荐触控尺寸；是否改为“取最近交叉点（无盲区）+ 预览确认落子”在 `ui-spec.md` 中定案。

---

## 4. Board 与 RuleEngine 详细设计

### 4.1 底层存储结构（17×17 哨兵一维数组）

- **选型理由**：
  - **一维数组**：内存地址连续，缓存局部性好，便于内部扫描与维护（**仅作 `Board` 内部存储，不对外泄漏**；跨层导出统一转换为标准 `15×15` 紧密一维数组）。
  - **边界哨兵**：外围增加一圈哨兵（15+2 = 17），四方向扫描时遇到 `-1` 自动停止，省去数组越界判断。
- **单元格取值定义（`sbyte[289]`）**：
  - `0`：空位
  - `1`：黑棋
  - `2`：白棋
  - `-1`：边界哨兵
- **哨兵宽度与跨层隔离说明**：一圈哨兵仅用于 `Board` 内部“逐格扩散、遇 `-1` 停止”的规则扫描，**绝不通过 `BoardSnapshot` 暴露给算法层或 UI 层**。`CreateSnapshot()` 统一导出标准 `15×15` 紧密一维数组（`byte[225]`）；C11 原生引擎在入口按需将其转换为引擎私有的更宽哨兵数组或 4 方向位棋盘（见 [game-controller.md](./game-controller.md) 第 8 节与 [actor.md](./actor.md) 第 4.6 节）。
- **内外坐标换算**（避免左侧与上侧失去哨兵保护）：
  - 逻辑坐标 `(0..14)` → 内部索引：
    `internalRow = row + 1`, `internalCol = col + 1`, `index = internalRow * 17 + internalCol`
  - 内部索引 → 逻辑坐标 `(0..14)`：
    `row = index / 17 - 1`, `col = index % 17 - 1`

> **未来优化预留（位棋盘 Bitboard）**：
> 初期不实现。由于 `BoardSnapshot` 已固定为存储无关的 `15×15` 标准协议，后期若需将 `Board` 底层替换为位棋盘（如每行用 16 位无符号整数分别表示黑/白子，高位恒 0 作哨兵），只需同步替换 `Board` 内部存储与配套的 `IRuleEngine` 实现并保持 `CreateSnapshot()` 导出格式一致，即可在不改动 UI、业务层与任何 `ISearchEngine` 算法的前提下完成切换。另注：AI 算法的高性能位棋盘（如 4 方向 2-bit 位线）应在各自引擎的私有工作区中独立维护，不依赖 `Board` 的底层存储形态。横向 5 连并行判定示例如下：
> ```c
> m1  = rowBits & (rowBits >> 1); // 连续 2 子
> m2  = m1 & (m1 >> 2);           // 连续 4 子
> win = m2 & (rowBits >> 4);      // 非 0 即存在 5 连
> ```

### 4.2 胜负判定规则（策略模式 `IRuleEngine`）

将胜负与禁手判定抽象为策略接口，由 `Board.Reset(RuleKind rule)` 按本局 `MatchConfig.Rule` 选择对应实现。初期实现无禁手规则（`Freestyle`），未来可无痛切换黑棋禁手（Renju）规则。

| `RuleKind` | 实现类 | 胜利条件 | 状态 |
| :--- | :--- | :--- | :--- |
| `Freestyle` | `FreestyleRuleEngine` | 任意一方连续同色 `count >= 5` | 初期实现 |
| `Standard` | `StandardRuleEngine` | 任意一方连续同色**恰好** `count == 5`（长连不算胜、也不判负，对局继续） | 预留 |
| `Renju` | `RenjuRuleEngine` | 黑棋恰好五连；白棋 `count >= 5`；黑棋禁手判负 | 预留 |

> 术语说明：业界（含 Gomocup）中 “Standard Gomoku” 指恰好五连，“Freestyle Gomoku” 指五连或以上，命名与之保持一致。

- **`IRuleEngine` 接口契约**（`internal interface`，不对外程序集暴露 `17×17` 内部存储布局）：
  - `RuleEvalResult Evaluate(ReadOnlySpan<sbyte> grid, int lastMoveIndex, sbyte player, int moveCount)`
  - 约定在 `Board.PlaceMove` **已将当前落子写入 `grid` 并递增 `moveCount` 之后**调用，返回 `RuleEvalResult(MoveResult Result, ImmutableArray<Coord> WinningLine)`（未分胜负时为 `ImmutableArray<Coord>.Empty`）。
  - **跨层类型约定**：`Board` 内部数组与 `IRuleEngine` 使用 `sbyte`（`-1` 哨兵 / `0` 空 / `1` 黑 / `2` 白）以贴合内部哨兵扫描；跨层快照 `BoardSnapshot.Cells` 使用标准无符号 `byte`（`0` 空 / `1` 黑 / `2` 白，长度固定 `225`，无哨兵，直接兼容 C11 `const uint8_t*`）；其余对外公开 API（`GetCurrentPlayer`、`BoardSnapshot.CurrentPlayer`、`HookContext`、`GameController` 事件与方法）统一使用 `int`（`1` 黑 / `2` 白）。

- **规则判定算法与优先级**：
  - **判定优先级（严格顺序）**：**五连胜 > 黑棋禁手（连珠规则） > 满 225 步平局**。即第 225 步落子若同时达成五连则判胜（绝杀），若在连珠规则下触发禁手则判白胜，仅当均未命中且 `moveCount == 225` 时才返回 `MoveResult.Draw (3)`。
    - **无禁手规则（`FreestyleRuleEngine`）**：任意一方连续同色棋子 `count >= 5` 即判胜。
    - **恰好五连规则（`StandardRuleEngine`，预留）**：任意一方仅 `count == 5` 判胜。
    - **连珠禁手规则（`RenjuRuleEngine`，预留）**：黑棋仅**精确五连（`count == 5`）**优先于所有禁手（含长连、三三、四四）判胜；若一子同时在某方向形成精确五连、另一方向形成长连，仍以精确五连优先判黑胜，因此实现时需扫描全部 4 个方向确认无 `count == 5` 后，再判定长连（`count >= 6`）或三三/四四禁手判白胜（`MoveResult.Forbidden`）；白棋无禁手，`count >= 5` 即判胜。
  - 以最新落子内部索引 `x` 为焦点，定义 4 个方向步长：`[1, 17, 18, 16]`（横向、纵向、主对角线 `17+1`、副对角线 `17-1`）。
  - 对每个方向，分别沿正方向 `+step` 和反方向 `-step` 逐格扩散，遇到非当前棋色（空位、异色或 `-1` 哨兵）立即停止。
  - 若连续同色棋子数满足当前规则的胜利条件（见上表），则判定当前执子方获胜；**长连胜利（超过 5 子，仅 `Freestyle` 或 `Renju` 白棋）时，返回该方向上全部连续同色棋子坐标**。返回的 `WinningLine` **必须按该方向从一端到另一端连续有序排列**（例如从 `-step` 最远端依次递增至 `+step` 最远端），确保 UI 绘制胜利连线时可直接取首尾端点 `WinningLine[0]` → `WinningLine[^1]` 而无需重新排序。若一步棋同时在多个方向形成五连（双五连交叉），按步长数组 `[1, 17, 18, 16]` 的遍历顺序，**返回首个满足当前规则胜利条件的方向的全部连续棋子坐标**（`Renju` 黑棋与 `Standard` 规则只认 `count == 5` 的方向，长连方向不计入命中）。
  - 初期使用 `for` 循环保持清晰；四方向循环展开仅作为后期按需优化项。

### 4.3 状态定义与方法契约

- **基础值类型**：
  - `Coord`：`readonly record struct Coord(int Row, int Col)`，表示 `0..14` 逻辑坐标，零堆分配且支持值相等比较。

- **内部状态与并发安全**：
  - `_syncRoot`：内部轻量同步锁对象（`object`），统一保护 `CanPlaceMove`、`PlaceMove`、`Undo`、`Reset`、`CreateSnapshot` 以及 `GetCell`、`GetLastMove`、`GetWinningLine` 等公开读写查询之间的互斥，确保控制器在 `before_undo` 阶段或外部并发查询时不会与后台 `PlaceMove` 发生快照撕裂或 `Stack<int>` 扩容数据竞争。
  - `grid`：`sbyte[289]` 棋盘数组
  - `history`：落子历史（`int[225]` 定长数组 + `moveCount` 作为栈顶指针，直接存储 17×17 内部一维索引；零分配、可按落子顺序遍历，`CreateSnapshot()` 将 `history[moveCount - 1]` 换算为逻辑坐标 `Coord` 作为 `LastMove`）
  - `rule` / `ruleEngine`：本局 `RuleKind` 及对应 `IRuleEngine` 实例，由 `Reset(rule)` 设置
  - `moveCount`：已落子数（`moveCount % 2 == 0` 为黑方执子，否则为白方；对外属性 `MoveCount` 与 `GetCurrentPlayer()` 使用 `Volatile.Read` 语义，支持控制器悔棋阶段一的并发安全预检）
  - `status`：棋盘规则层自然终局状态（`Playing` / `BlackWin` / `WhiteWin` / `Draw`）。**单一事实来源（SSOT）约束**：`Board.status` 仅反映棋盘规则层面的自然终局（五连/禁手/满盘平局），用于防止棋盘自身被误写；因认输、超时、AI 非法落子判负或异常导致的非棋盘终局由 `GameController._state` 统一裁定，业务层与 UI 判定对局是否结束必须唯一以 `GameController.State` 为准。
  - `winningLine`：获胜连线坐标列表，类型为**真正不可变的值语义集合** `ImmutableArray<Coord>`（未分胜负或禁手判负时为 `ImmutableArray<Coord>.Empty`；`Reset(rule)` 时直接替换为 `ImmutableArray<Coord>.Empty`，确保 `game_ended` 事件引用的连线快照既不会因后续重开被修改，也无法被消费方强转篡改元素）

- **对外方法签名**：

| 方法 | 入参 | 返回值 | 行为与边界约束 |
| :--- | :--- | :--- | :--- |
| `CanPlaceMove(coord)` | `Coord` (`0..14`) | `bool` | 轻量前置合法性校验：检查当前 `status == Playing`、`coord.IsInBounds()` 且对应格为空位（`0`），不修改盘面。供 `GameController` 在触发 `before_move` 钩子前拦截越界或占位坐标。 |
| `PlaceMove(coord)` | `Coord` (`0..14`) | `MoveResult` | 校验状态与空位、更新盘面与历史栈、调用规则引擎判定胜负。**终局后拒绝落子并返回非法**。若规则引擎返回 `Forbidden (4)`，保留该黑子落点与历史记录，将 `status` 置为 `WhiteWin` 且 `winningLine` 保持 `ImmutableArray<Coord>.Empty`，以便 UI 渲染禁手落点。 |
| `Undo()` | 无 | `bool` | 弹出历史栈顶并清除棋子、回退回合。**空棋盘（0 步）或已分出胜负/平局后禁止悔棋，返回 `false`**。 |
| `Reset(rule)` | `RuleKind` | `void` | 切换本局规则引擎，清空历史、重置 `moveCount = 0`、`status = Playing`、`winningLine = ImmutableArray<Coord>.Empty`，并**仅将内部 `15×15` 区域归零（或清零后重建外圈 `-1` 哨兵），严禁直接 `Array.Clear(grid)` 抹除边界哨兵**。 |
| `GetCell(row, col)` | `0..14` 行列号 | `0 \| 1 \| 2` | 查询指定交叉点状态；越界抛出 `ArgumentOutOfRangeException`。 |
| `CurrentPlayer`（只读属性） | 无 | `1 \| 2` | 返回当前执子方（基于 `Volatile.Read` 读取 `moveCount` 推算）。 |
| `LastMove`（只读属性） | 无 | `Coord?` | 返回最后一手坐标，用于 UI 高亮；空棋盘返回 `null`。 |
| `GetMoveHistory()` | 无 | `ImmutableArray<Coord>` | 按落子顺序返回全部已落子坐标（含开局手顺），供 UI 显示手数与棋谱导出。 |
| `GetWinningLine()` | 无 | `ImmutableArray<Coord>` | 返回获胜连线全部坐标（长连返回全部连续棋子；未分胜负或禁手判负返回 `ImmutableArray<Coord>.Empty`）。 |
| `CreateSnapshot()` | 无 | `BoardSnapshot` | 导出给 AI 与事件系统的只读轻量快照（含标准 `15×15` `byte[225]` 副本、`CurrentPlayer`、`MoveCount`、`LastMove`、`Rule`），彻底屏蔽 `Board` 内部存储布局，避免搜索或订阅者污染主棋盘。 |

- **`BoardSnapshot` 结构定义**（存储无关的跨层标准协议，公开构造函数对 `cells` 执行防御性深拷贝并校验 `currentPlayer`/`moveCount`/`lastMove` 不变式，供 AI、UI 与事件系统只读使用，可直接对接 C11 P/Invoke）：
  - `BoardSize`：`const int = 15`（棋盘边长常量）
  - `Cells`：`ReadOnlyMemory<byte>`（底层为标准 `15×15` 紧密行主序 `byte[225]` 深拷贝，索引为 `row * 15 + col`，取值 `0` 空 / `1` 黑 / `2` 白，**不含任何哨兵**；对外只读防篡改；P/Invoke 时可固定指针零拷贝传给 C 引擎的 `const uint8_t*`（长度固定 `225`），但原生侧必须先转换并复制到引擎私有工作缓冲区（如更宽哨兵数组或 4 方向位棋盘）再搜索，**严禁原地修改**，因为同一回合的非法重试会复用同一快照）
  - `GetCell(int row, int col)`：`byte`（便携只读查询方法，返回 `Cells.Span[row * 15 + col]`，越界抛出 `ArgumentOutOfRangeException`，供 UI、钩子与托管算法使用）
  - `CurrentPlayer`：`int`（`1` 黑 / `2` 白，由 `Board` 统一给出，AI 无需自行数子推算）
  - `MoveCount`：`int`（当前总落子数，`0..225`）
  - `LastMove`：`Coord?`（最后一手的 `0..14` 逻辑坐标；空棋盘时为 `null`，彻底消除 `17×17` 内部索引泄漏；FFI 传参时如需标量可换算为 `row * 15 + col` 或空盘 `-1`）
  - `Rule`：`RuleKind`（本局规则，AI 据此决定是否需要规避黑棋禁手）

- **`MoveResult` 返回码**：
  - `0`：正常继续
  - `1`：黑胜
  - `2`：白胜
  - `3`：平局（满 225 步且未分胜负）
  - `-1`：非法落子（越界、已有棋子、或对局已结束）
  - `4`：黑棋禁手（预留）

---

## 5. 模块详细设计文档索引

本文件保留项目顶层架构、技术栈约束与核心数据结构基准；各子系统的完整状态机、协议与实现规格拆分至独立文档维护：

| 文档 | 覆盖范围 | 状态 |
| :--- | :--- | :--- |
| [event-system.md](./event-system.md) | 三层事件架构（对标 `pi`：`subscribe` 只读流 / `on` 生命周期拦截钩子 / `events.on & emit` 跨模块总线）、全量事件契约与 C# 落地映射 | 已完成 |
| [game-controller.md](./game-controller.md) | 控制器状态机、防重入与取消协议（含代际提交点）、回合主循环、超时判负、全场景悔棋策略、无头 Benchmark 入口与移交 interop 的契约约束 | 已完成 |
| [actor.md](./actor.md) | `IActor` 统一契约、`HumanActor` 推转拉适配器、`AIActor` 通用调度壳 + `ISearchEngine` 语言无关算法插槽、`RemoteActor` 占位与跨层契约核对 | 已完成 |
| [UI.md](./UI.md) | UI 表现层定位、棋盘几何比例与坐标换算、移动端触控定案、渲染图层顺序、事件对接恢复协议与控制栏状态矩阵 | 已完成 |
| [engineering-and-release.md](./engineering-and-release.md) | 轻量 DDD 架构分层、Monorepo 仓库布局、C11/CMake 原生构建集成、SemVer 版本号管理、Git 规范与 GitHub Actions CI/CD 流水线 | 已完成 |
| [background.md](./background.md) | 五子棋与连珠（Renju）规则背景、禁手说明与算杀核心术语（VCF / VCT） | 参考背景 |
| [algo.md](./algo.md) | 五子棋 AI 算法谱系梳理（启发式、博弈树搜索、算杀与证明树、MCTS、深度学习/NNUE） | 调研参考 |
| `benchmark-and-test.md`（待建） | 分层单元测试边界用例与无头控制台 Benchmark 基准测试框架（多策略循环赛、交换先后手、开局库、统计指标） | 待设计（下一步） |
| `ai-algorithms.md`（待建） | 多策略 `ISearchEngine` 算法梯队（评估函数、Alpha-Beta、迭代加深、置换表、VCF/VCT、MCTS 等）与 C11 ABI / P/Invoke 规格 | 待设计（算法阶段） |
