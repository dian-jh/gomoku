# GameController 层详细设计

## 1. 模块定位与职责边界

`GameController` 是对局系统的**唯一调度中枢（裁判）**，位于 `UI 层` 与 `Board / Actor 层` 之间。

- **拥有权限**：唯一有权调用 `Board.PlaceMove`、`Board.Undo`、`Board.Reset` 的模块。
- **核心职责**：
  1. 维护对局控制状态机（`Idle` / `Playing` / `Finished`）。
  2. 驱动异步回合主循环，协调当前执子方 `Actor` 决策。
  3. 管理 `CancellationToken`、防重入代际号、代际提交锁与异步指令互斥，保证并发安全。
  4. 执行与模式相关的悔棋步数策略、认输判定与单步超时判负（**超时由控制器自行计时强制执行，不依赖 Actor 配合**）。
  5. 采集每步耗时并通过 [event-system.md](./event-system.md) 向外派发结构化事件。
- **明确不负责**：不关心 UI 如何渲染、不关心 `Actor` 底层是鼠标点击还是 C 语言搜索树、不实现具体的五子棋胜负算法。

---

## 2. 内部核心状态与字段设计

| 字段               | 类型（概念）                               | 职责说明                                                                                                                                                                                                                                                                                  |                                    |
| :----------------- | :----------------------------------------- | :---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------- |
| `_board`           | `Board`                                    | 棋盘核心实例                                                                                                                                                                                                                                                                              |                                    |
| `_actors`          | `Map<1                                     | 2, Actor>`                                                                                                                                                                                                                                                                                | 黑方（`1`）与白方（`2`）决策者映射 |
| `_state`           | `ControllerState` (`volatile int` 底层)    | 控制器状态：`Idle` / `Playing` / `Finished`（使用原子/易失读写，确保 `UndoAsync` 预检读取无撕裂）                                                                                                                                                                                         |                                    |
| `_sessionId`       | `number` (`long`)                          | 对局递增版本号（对外可见），**仅在 `StartNewGameAsync` / `ResetAsync` / `RunMatchToCompletionAsync` 开启新局时递增**，同一局内悔棋保持不变，确保整局事件流与棋谱局号首尾一致（C# 统一使用 `Interlocked.Increment` / `Interlocked.Read`，保障 32 位 Android ARMv7 等平台 64 位读写原子性） |                                    |
| `_activeSessionId` | `number` (`long`)                          | 当前尚未触发`game_shutdown` 的活跃局号（`0` 表示无活跃局）。**只能通过 `Interlocked.CompareExchange(ref _activeSessionId, 0, sessionId)` 按指定局号归零**，保证每个已启动的 `sessionId` 有且仅有一次 `game_shutdown`，且旧循环永远无法误关闭新局                                          |                                    |
| `_loopGeneration`  | `number` (`long`)                          | 循环代际号（控制器内部专用），每次`CancelCurrentLoopAsync()`（含开新局、重开、悔棋、认输、销毁）时**在 `_genLock` 内**递增，用于防重入与丢弃旧循环滞后决策                                                                                                                                |                                    |
| `_genLock`         | `object`（轻量同步锁）                     | 代际提交锁。保护“递增`_loopGeneration`”与主循环“代际校验 + 棋盘写入 + 终局状态写入”的原子性（见 4.6）。**临界区内禁止 `await`、禁止派发事件、禁止调用钩子**                                                                                                                               |                                    |
| `_turnCts`         | `CancellationTokenSource?`                 | 当前主循环的外部中断取消源（循环级，跨回合复用）；主循环只使用启动时捕获的`Token`，**绝不读取该字段**                                                                                                                                                                                     |                                    |
| `_loopTask`        | `Task?`                                    | 当前运行中的主循环任务句柄，用于中断时等待旧循环退出                                                                                                                                                                                                                                      |                                    |
| `_opLock`          | `AsyncLock` (`SemaphoreSlim(1,1)`)         | 串行化外部控制指令（`StartNewGameAsync` / `ResetAsync` / `UndoAsync` / `ResignAsync` / `DisposeAsync` / `RunMatchToCompletionAsync` 的启停阶段），防止连点竞态（**主循环 `runLoop` 绝不获取此锁，避免与 `await _loopTask` 死锁**）                                                        |                                    |
| `_disposed`        | `bool` (`int` 原子标记)                    | 销毁幂等标记；销毁后所有外部控制写操作直接抛出`ObjectDisposedException`                                                                                                                                                                                                                   |                                    |
| `_eventSeq`        | `long`                                     | 核心事件全局递增序号（`Interlocked.Increment`），每次 `subscribe` 事件派发前分配，供 `GetStateSnapshot()` 与事件流去重对齐                                                                                                                                                                |                                    |
| `_lastEnd`         | `GameEndInfo?`                             | 本局终局信息（`Winner`、`Reason`、`WinningLine`、`TotalMoves`、`Detail`）；终局提交时写入，开启新局时清空。供断线重连恢复胜负结果与胜利连线                                                                                                                                               |                                    |
| `_config`          | `MatchConfig`（C# `sealed record` 不可变） | 对局配置，见下表；使用不可变`record` 确保 `ResetAsync()` 安全复用而不被外部篡改                                                                                                                                                                                                           |                                    |
| `_eventBus`        | `EventSystem`                              | 三层事件系统（详见[event-system.md](./event-system.md)）：对外暴露 `subscribe`、`on`、`events`                                                                                                                                                                                            |                                    |

**`MatchConfig` 字段**：

| 字段                  | 类型                                             | 默认值           | 约束与说明                                                                                                                                                                    |
| :-------------------- | :----------------------------------------------- | :--------------- | :---------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Rule`                | `RuleKind`（`Freestyle` / `Standard` / `Renju`） | `Freestyle`      | 本局规则，`Board.Reset(rule)` 时切换对应 `IRuleEngine`；通过 `BoardSnapshot.Rule` 与 `game_started.rule` 告知 AI 与 UI                                                        |
| `OpeningMoves`        | `ImmutableArray<Coord>`                          | `Empty`          | 开局手顺（开局库 / 固定开局），开局时由控制器按黑白交替直接落盘：**不派发 `turn_started` / `move_applied`、不计时、不可被悔棋回退**，通过 `game_started.openingMoves` 告知 UI |
| `MoveTimeoutMs`       | `int?`                                           | `null`（不限时） | 单步时限（覆盖本回合全部时间，含非法重试与`before_move` 钩子耗时）                                                                                                            |
| `MaxAiInvalidRetries` | `int`                                            | `0`              | 非人类 Actor 单回合允许的非法落子次数，超过即判负（`0` 表示首次非法直接判负）                                                                                                 |
| `HookErrorPolicy`     | `FailOpen` / `FailClosed`                        | `FailOpen`       | 可拦截钩子异常策略，见[event-system.md](./event-system.md) 第 5 节                                                                                                            |
| `LoopExitGraceMs`     | `int`                                            | `2000`           | `CancelCurrentLoopAsync` 等待旧循环退出的宽限期，超时后放弃旧循环（见 4.2）                                                                                                   |

---

## 3. 状态机与操作权限矩阵

### 3.1 状态转换图

```text
                  StartNewGame / RunMatch
   +------+  ------------------------------->  +---------+   Undo（停机后以新代际重启，仍为 Playing）
   | Idle |                                    | Playing | ------+
   +------+  <-------------------------------  +---------+ <-----+
      ^        RunMatch 被 ct 取消 / Dispose      |     ^
      |                                          |     |  StartNewGame / Reset
      |              五连胜 / 平局 / 认输 / 超时 /   |     |  （Playing 状态下发起时，内部短暂经过 Idle）
      |              禁手 / 非法判负 / 异常          v     |
      |                  Dispose               +----------+
      +--------------------------------------- | Finished |
                                               +----------+
```

### 3.2 操作权限矩阵

| 外部操作                                   |  `Idle`  | `Playing` | `Finished` | 执行行为                                                                                                                                                                                                                                                                                                                                                                                                                       |                                                                                                                                                                                                                                                                                                                       |
| :----------------------------------------- | :------: | :-------: | :--------: | :----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `StartNewGameAsync(black, white, config?)` |   允许   |   允许    |    允许    | 严格按序执行：中断旧循环 → 若旧局未关闭则派发`game_aborted(oldId, 'restarted')` 并补发 `game_shutdown(oldId, 'aborted')` → 归位 `_state = Idle` → 绑定新双方与 `config`、`Board.Reset(config.Rule)`、落入 `OpeningMoves`、清空 `_lastEnd`、递增 `_sessionId` → 触发 `before_game_start`（`ctx.State == Idle`）→ 置 `_state = Playing` 与 `_activeSessionId = _sessionId` → 派发 `game_started(isReset: false)` → `StartLoop()` |                                                                                                                                                                                                                                                                                                                       |
| `ResetAsync()`                             | **禁止** |   允许    |    允许    | 沿用当前双方与`_config`，执行与 `StartNewGameAsync` 相同的序列（中止原因同为 `'restarted'`），最终派发 `game_started(isReset: true)`                                                                                                                                                                                                                                                                                           |                                                                                                                                                                                                                                                                                                                       |
| `UndoAsync()`                              |   禁止   | 条件允许  |  **禁止**  | 终局锁定不允许悔棋；`Playing` 状态下按第 6 节悔棋策略（预检 + 停机复核）校验并执行，**不递增 `_sessionId`**                                                                                                                                                                                                                                                                                                                    |                                                                                                                                                                                                                                                                                                                       |
| `ResignAsync(player)`                      |   禁止   |   允许    |    禁止    | 先校验`player` 合法性（非 `1                                                                                                                                                                                                                                                                                                                                                                                                   | 2`抛`ArgumentOutOfRangeException`）；非 `Playing`直接返回`false`（不中断循环）；否则中断当前循环并等待退出，**复核 `\_state == Playing`** 后判对方获胜，进入 `Finished`、写入 `\_lastEnd`、派发 `game_ended(reason: 'resign')`并触发`game_shutdown('finished')`（若停机瞬间已自然终局则直接返回 `false`，不重复派发） |
| `DisposeAsync()`                           |   允许   |   允许    |    允许    | 幂等销毁：中断旧循环、若存在未关闭活跃局则派发`game_aborted('disposed')` 并触发 `game_shutdown('disposed')`、清空事件订阅与钩子、释放 `_opLock` 占用（不调用 `_opLock.Dispose()` 以避免并发排队线程抛异常）                                                                                                                                                                                                                    |                                                                                                                                                                                                                                                                                                                       |

**统一不变量**：`_state == Playing` 当且仅当存在一个运行中的主循环（或正处于 `_opLock` 临界区内的“停机 → 改盘 → 重启”过程中）。所有“停机 → 改盘 → 重启”路径（`StartNewGameAsync`、`ResetAsync`、`UndoAsync`）必须用 `try / catch` 保证：

- 在置 `_state = Playing` **之前**抛出异常：保持 `Idle` 并向调用方抛出；
- 在置 `_state = Playing` **之后**、`StartLoop()` 完成前抛出异常（或悔棋回退失败）：记录日志并按非落子终局提交（`winner: 0`, `reason: 'error'`）进入 `Finished`，派发 `game_ended` 与 `game_shutdown('finished')`，**绝不留下“状态为 `Playing` 但无运行循环”的孤立状态**。

### 3.3 外部控制与只读查询契约（C#）

**写操作（控制指令）**：所有入参合法性校验（`ArgumentNullException` / `ArgumentOutOfRangeException` / `ArgumentException`）必须在**获取 `_opLock` 与中断当前循环之前**完成，避免非法参数误中断进行中的对局。

| 方法签名                                                                                                                               | 返回值               | 异常与边界约束                                                                                                                                                                                                                                                                       |
| :------------------------------------------------------------------------------------------------------------------------------------- | :------------------- | :----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Task<long> StartNewGameAsync(IActor black, IActor white, MatchConfig? config = null)`                                                 | 新对局`sessionId`    | **前置校验**：`black` / `white` 为 `null` 抛 `ArgumentNullException`；`MoveTimeoutMs` 非空且 `<= 0`、`MaxAiInvalidRetries < 0` 或 `LoopExitGraceMs <= 0` 抛 `ArgumentOutOfRangeException`；`OpeningMoves` 校验（见下）失败抛 `ArgumentException`；已销毁抛 `ObjectDisposedException` |
| `Task<bool> ResetAsync()`                                                                                                              | 是否成功重开         | `Idle` 状态返回 `false`；已销毁抛 `ObjectDisposedException`                                                                                                                                                                                                                          |
| `Task<bool> UndoAsync()`                                                                                                               | 是否成功悔棋         | `Idle` / `Finished` 或策略不允许返回 `false`；已销毁抛 `ObjectDisposedException`                                                                                                                                                                                                     |
| `Task<bool> ResignAsync(int player)`                                                                                                   | 是否成功认输         | **前置校验**：`player` 不在 `{1, 2}` 抛 `ArgumentOutOfRangeException`；非 `Playing` 或停机瞬间已自然终局返回 `false`；已销毁抛 `ObjectDisposedException`                                                                                                                             |
| `Task<MatchSummary> RunMatchToCompletionAsync(IActor black, IActor white, MatchConfig? config = null, CancellationToken ct = default)` | 结构化`MatchSummary` | 前置校验同`StartNewGameAsync`；外部 `ct` 触发或对局中途被外部强行中断时抛出 `OperationCanceledException`                                                                                                                                                                             |
| `ValueTask DisposeAsync()`                                                                                                             | `ValueTask`          | 实现`IAsyncDisposable`，支持幂等多次调用                                                                                                                                                                                                                                             |

**`OpeningMoves` 前置校验**：长度 `< 225`；每个坐标位于 `0..14`；在一个使用 `config.Rule` 的临时 `Board` 上按黑白交替依次 `PlaceMove`，**每一步都必须返回 `Continue (0)`**（不允许重复点、开局即终局或触发禁手）。

**只读查询成员（线程安全，不获取 `_opLock`）**：

| 成员签名                                     | 返回值                    | 说明                                                                                                                                                                                                                                                                                                                                                                                                                              |                                                    |                                                                                           |
| :------------------------------------------- | :------------------------ | :-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------- | ----------------------------------------------------------------------------------------- |
| `ControllerState State { get; }`             | `Idle                     | Playing                                                                                                                                                                                                                                                                                                                                                                                                                           | Finished`                                          | 基于`Volatile.Read` 读取当前控制器状态；UI 与业务层判定对局是否结束的唯一事实来源（SSOT） |
| `long SessionId { get; }`                    | 当前局号                  | 基于`Interlocked.Read` 原子读取最新局号（初始为 `0`，兼容 32 位平台）                                                                                                                                                                                                                                                                                                                                                             |                                                    |                                                                                           |
| `int MoveCount { get; }`                     | 当前步数                  | 透传`_board.MoveCount`（`Volatile.Read`）                                                                                                                                                                                                                                                                                                                                                                                         |                                                    |                                                                                           |
| `int CurrentPlayer { get; }`                 | `1                        | 2`                                                                                                                                                                                                                                                                                                                                                                                                                                | 透传`_board.CurrentPlayer`（`Volatile.Read`） |                                                                                           |
| `BoardSnapshot GetBoardSnapshot()`           | `BoardSnapshot`           | 透传`_board.CreateSnapshot()`（由 `Board` 内部轻量锁保障快照一致性）                                                                                                                                                                                                                                                                                                                                                              |                                                    |                                                                                           |
| `ControllerStateSnapshot GetStateSnapshot()` | `ControllerStateSnapshot` | 供中途订阅、页面重建、断线重连一次性恢复视图，字段：`Seq`、`SessionId`、`State`、`Config`（含 `Rule` 与 `OpeningMoves`）、`BlackInfo` / `WhiteInfo`（`ActorDescriptor`）、`Board`（`BoardSnapshot`）、`End`（`GameEndInfo?`）。**读取顺序约束：必须最先读取 `Seq = Volatile.Read(_eventSeq)`，再读取其余字段**，保证所有 `seq <= Seq` 的事件对应的状态变更都已体现在快照中（消费协议见 [event-system.md](./event-system.md) 2.1） |                                                    |                                                                                           |

---

## 4. 防重入与异步取消协议

为彻底杜绝“AI 思考中途玩家快速连点重开/悔棋导致两个主循环同时修改 `Board`”的竞态 Bug，采用 **`_opLock` + `_loopGeneration`（`_genLock` 提交点）+ 带宽限期的 `await _loopTask`** 三重保障。

### 4.1 外部控制指令串行化与无死锁约定

- 所有控制入口必须先获取 `_opLock`，在 `finally` 中释放。除 `DisposeAsync` 外，其余写操作在**获取 `_opLock` 之前与之后均需检查 `_disposed`**（Double-Check），若已销毁则立即抛出 `ObjectDisposedException`。确保同一时刻最多只有一个外部状态变更指令在执行。
- **防死锁铁律**：
  1. 主循环 `runLoop` 永远不获取 `_opLock`。主循环与外部指令的并发隔离完全通过 `_loopGeneration` 失效 + `_genLock` 提交点 + 等待旧循环退出实现；所有外部指令对 `_board` / `_state` 的写操作以及关键状态复核，都必须在 `CancelCurrentLoopAsync()` 返回之后执行。
  2. 任何 `subscribe` / `events.on` 回调与 `on` 生命周期钩子**严禁同步调用并 `await` 控制器写操作**；需要联动控制指令时必须异步脱钩派发（如 `Task.Run` 或 UI 调度器）。
  3. **运行时重入检测**：控制器在派发回调与执行钩子期间设置 `AsyncLocal<bool>` 标记；写操作入口检测到该标记时直接抛出 `InvalidOperationException`（说明违反铁律 2），而不是静默死锁。
  4. 控制器内部所有 `await` 一律使用 `ConfigureAwait(false)`，避免从 UI 线程调用时续体被调度回 UI 线程而与同步等待 UI 的订阅者互锁。

### 4.2 标准中断流程：`CancelCurrentLoopAsync()`

1. 在 `_genLock` 内递增 `_loopGeneration`（立刻让旧循环持有的 `myLoopGen` 失效，旧循环此后无法通过任何提交点；**不递增 `_sessionId`**）。
2. 调用 `_turnCts?.Cancel()`，向当前正在等待的 `HumanActor`、正在搜索的 `AIActor` 与正在执行的异步钩子发出取消信号。
3. 若 `_loopTask != null`，以 `LoopExitGraceMs` 为上限等待其退出：
   - 正常退出或以 `OperationCanceledException` 结束：忽略；
   - 因未预期异常 Faulted：记录错误日志并**吞掉该异常**，绝不阻断后续 `ResetAsync` / `StartNewGameAsync` / `DisposeAsync`；
   - **宽限期内未退出**（例如某个钩子或订阅者忽略取消并长期阻塞）：记录 `loop_abandoned` 错误日志并放弃等待。放弃是安全的：旧循环恢复后无法通过 `_genLock` 提交点写入 `_board` / `_state`（见 4.6），也无法关闭新局的 `game_shutdown`（见 4.3）。
4. 正常退出时释放 `_turnCts`；放弃旧循环时只置空引用、**不调用 `Dispose()`**（避免僵死循环恢复后访问已释放对象）。最后置空 `_turnCts` 与 `_loopTask`。
5. 只有在此之后，才允许对 `_board` 执行 `Reset(rule)` 或 `Undo()`，或由 `ResignAsync` 复核并终局。

### 4.3 `game_shutdown` 幂等保障：`EnsureSessionShutdownAsync(sessionId, shutdownReason, endReason?)`

- 开启新局时 `_activeSessionId = _sessionId`；触发 `game_shutdown` 前执行 `Interlocked.CompareExchange(ref _activeSessionId, 0, sessionId)`，**仅当返回值等于传入的 `sessionId` 时**才执行钩子，否则直接返回。
- 无论触发来源是自然终局（`runLoop`）、认输（`ResignAsync`）、中途强行重开/开新局（`shutdownReason = 'aborted'`）、Benchmark 被 `ct` 取消（`'aborted'`），还是控制器销毁（`'disposed'`），均统一经由此方法触发，**严格保证每个已启动的 `sessionId` 有且仅有一次 `game_shutdown`**。
- 非 `'finished'` 来源在调用前必须先派发 `subscribe` 事件 `game_aborted`（同一 `sessionId`），使只订阅事件流的消费方（UI、棋谱录制器）也能感知中止。

### 4.4 `Actor` 取消异常约定

- 当传入的 `CancellationToken` 被触发时，`Actor.RequestMoveAsync` 应尽快抛出 `OperationCanceledException`（C 语言 AI 通过共享的 `cancelFlag` 尽快返回，由 `AIActor` 封装层抛出）。
- **控制器不依赖 Actor 配合**：主循环对 `RequestMoveAsync` 返回的任务施加控制器侧的外部取消与单步截止时间（见 5.2），Actor 忽略取消时主循环仍能按时退出或判超时；被放弃的 Actor 任务必须挂接续体观察其异常，防止 `UnobservedTaskException`。
- 若 `Actor.RequestMoveAsync` 抛出**非取消异常**（如原生动态库加载失败、非法内存/状态异常或网络断开），主循环顶层捕获并记录日志，按非落子终局提交进入 `Finished`（`winner: 0`, `reason: 'error'`, `detail: err.Message`）并触发 `game_shutdown('finished')`。

### 4.5 控制器销毁生命周期：`DisposeAsync()`（`IAsyncDisposable`）

1. 原子检查并置位 `_disposed`（`Interlocked.Exchange(ref _disposed, 1) == 1` 时直接返回，保证幂等）。
2. 获取 `_opLock`。
3. 调用 `await CancelCurrentLoopAsync()`。
4. 若存在未关闭活跃局：派发 `game_aborted(abortReason: 'disposed')`，再调用 `EnsureSessionShutdownAsync(activeId, 'disposed')`。
5. 将 `_state` 置为 `Idle`，清空事件系统内所有 `subscribe`、`on`、`events.on` 订阅引用。
6. 在 `finally` 中仅调用 `_opLock.Release()`，**不调用 `_opLock.Dispose()`**（避免销毁瞬间正在 `WaitAsync()` 排队的其他写操作线程抛出未预期的 `ObjectDisposedException`；`SemaphoreSlim` 未访问 `AvailableWaitHandle` 时无非托管句柄，交由 GC 回收）。

### 4.6 代际提交点（Commit Point）规则

主循环对共享状态的写操作只有两类“提交”，**两类都必须在 `_genLock` 内一次完成**：

| 提交类型                     | 锁内操作                                                                                                                                     | 校验失败处理                           |
| :--------------------------- | :------------------------------------------------------------------------------------------------------------------------------------------- | :------------------------------------- |
| 落子提交`CommitMove`         | 校验`myLoopGen == _loopGeneration` → `_board.PlaceMove(row, col)` → 若结果为终局（胜 / 平 / 禁手）则置 `_state = Finished` 并写入 `_lastEnd` | 静默退出主循环，不写盘、不派发任何事件 |
| 非落子终局提交`CommitFinish` | 校验`myLoopGen == _loopGeneration` 且 `_state == Playing` → 置 `_state = Finished` 并写入 `_lastEnd`                                         | 同上                                   |

- 提交成功后的事件派发（`move_applied`、`game_ended`）与 `EnsureSessionShutdownAsync` 在锁外执行；即使此时代际已失效也照常完成（写入发生在失效之前，属于合法状态，订阅者必须看到）。
- 由于 4.2 第 1 步的代际递增同样在 `_genLock` 内，代际一旦失效，任何旧循环（包括被放弃的僵死循环）都不可能再写入 `_board` / `_state`；悔棋“停机窗口内 AI 恰好落子”的情况表现为：该提交先于代际递增完成，并在停机复核时被正确计入。

---

## 5. 回合主循环详细逻辑（含耗时采集与超时判负）

### 5.1 循环启动：`StartLoop()`

1. 新建 `_turnCts`。
2. **在调用线程（`_opLock` 临界区内）**捕获 `mySessionId = _sessionId`、`myLoopGen = _loopGeneration`、`loopToken = _turnCts.Token`。
3. `_loopTask = Task.Run(() => RunLoopAsync(mySessionId, myLoopGen, loopToken))`。**必须投递到线程池**，严禁直接调用 `RunLoopAsync(...)`（否则循环的同步部分——`turn_started` 派发、同步阻塞的 P/Invoke——会在持有 `_opLock` 的调用者线程乃至 UI 线程上执行）。
4. 主循环全程只使用这三个捕获值，不读取 `_turnCts` / `_sessionId` 字段。

### 5.2 单步执行步骤（外层回合循环 + 内层落子尝试循环）

为防止人类在限时局中通过反复点击已有棋子**刷新单步超时倒计时**，同时避免同一回合重复派发 `turn_started` 或丢失真实思考耗时，主循环采用两层结构。下文“存活”指 `myLoopGen == _loopGeneration` 且 `loopToken` 未取消。

1. **外层回合循环**每次迭代前检查 `_state == Playing` 且存活：
   1. 获取 `player = _board.CurrentPlayer`、`actor = _actors[player]`，初始化本回合 `consecutiveInvalid = 0` 与 `rejectedMoves = []`。
   2. 派发**一次** `turn_started`（携带 `mySessionId`），并生成本回合复用的只读快照 `turnSnapshot = _board.CreateSnapshot()`。
   3. 创建本回合复合取消源 `linkedCts`（绑定 `loopToken`；若配置了 `MoveTimeoutMs`，同时绑定本回合共享的 `timeoutCts`），记录 `turnStartTimestamp = Stopwatch.GetTimestamp()`。
2. **内层落子尝试循环**（在同一 `linkedCts`、`turnSnapshot`、`turnStartTimestamp` 生命周期内循环，直到落子合法、终局或被取消）：
   1. **请求落子（控制器强制截止）**：计算本回合剩余时间预算 `remainingBudgetMs`（未限时为 `null`），调用 `actor.RequestMoveAsync(turnSnapshot, rejectedMoves, remainingBudgetMs, linkedCts.Token)`，并对返回任务施加控制器侧等待：配置了时限时等待上限为本回合剩余时间（`MoveTimeoutMs - 已耗时`）且响应 `loopToken`，未配置时限时只响应 `loopToken`。Actor 忽略取消也不会拖住主循环。
   2. **异常三路分流**（按顺序判定）：
      - 已不存活（外部重开/悔棋/认输/销毁）：静默退出主循环。
      - 控制器侧等待超时，或 `timeoutCts` 已触发：`CommitFinish` 判对方获胜（`reason: 'timeout'`），派发 `game_ended`、触发 `EnsureSessionShutdownAsync(mySessionId, 'finished', 'timeout')` 并退出。
      - 其他（例如 `RemoteActor` 内部 `HttpClient` 超时抛出的 `TaskCanceledException`）：向上重新抛出，交由外层兜底按 `reason: 'error'` 终局，严禁静默退出导致假死在 `Playing`。
   3. **耗时采集与超时复核**：返回后立即采集 `elapsedMs = Stopwatch.GetElapsedTime(turnStartTimestamp).TotalMilliseconds`（`double`，含本回合此前所有非法尝试与钩子耗时）。**若配置了时限且 `elapsedMs >= MoveTimeoutMs`，即使返回了坐标也按超时判负**（与上一步相同处理），保证 Benchmark 公平。随后若已不存活，丢弃坐标并退出。
   4. **基础合法性前置校验**：`_board.CanPlaceMove(coord)` 返回 `false` 时执行 `HandleInvalid('occupied_or_out_of_bounds')`，**不触发 `before_move` 钩子**。
   5. **执行 `before_move` 钩子**（透传 `loopToken`，保证 `row`/`col` 为 `0..14` 内的空位）：钩子返回后若已不存活，静默退出；若任意钩子返回拦截，执行 `HandleInvalid(reason ?? 'blocked_by_hook')`。钩子耗时计入本回合剩余时间（不单独判负），钩子必须保持轻量。
   6. **落子提交 `CommitMove`**（见 4.6）：代际校验失败则静默退出；否则按 `PlaceMove` 结果分流：
      - `Invalid (-1)`（防御性兜底）：`HandleInvalid('occupied_or_out_of_bounds')`。
      - `Continue (0)`：派发 `move_applied`（含 `elapsedMs`），跳出内层循环进入下一回合。
      - `BlackWin (1) / WhiteWin (2) / Draw (3)`：先派发 `move_applied`（确保 UI 渲染制胜最后一子）→ 派发 `game_ended`（`winner`、`reason: 'five_in_a_row' | 'draw'`、`winningLine`、`totalMoves`）→ `EnsureSessionShutdownAsync(mySessionId, 'finished', reason)` → 退出。
      - `Forbidden (4)`（连珠规则黑棋禁手）：先派发 `move_applied`（确保 UI 渲染触发禁手的落点）→ 派发 `game_ended(winner: 2, reason: 'forbidden', winningLine: Empty)` → `EnsureSessionShutdownAsync(mySessionId, 'finished', 'forbidden')` → 退出。
3. **`HandleInvalid(reason)` 子流程**（上述三处统一引用）：派发 `invalid_move`（携带 `reason`），将坐标加入 `rejectedMoves`；
   - `HumanActor`：不切换执子方，内层循环继续重试（不重发 `turn_started`、不重置超时源与计时器）。
   - 非人类（`AIActor` / `RemoteActor`）：递增 `consecutiveInvalid`，超过 `MaxAiInvalidRetries` 时 `CommitFinish` 判对方获胜（`reason: 'illegal_move'`, `detail: reason`）；否则携带 `rejectedMoves` 重试（防止确定性 AI 对同一快照重复返回同一点）。`RemoteActor` 一侧通常是人，远端客户端必须在本地预校验坐标，避免误点即判负。
4. 每回合结束时在 `finally` 中释放本回合的 `linkedCts` / `timeoutCts`。
5. **外层兜底**：捕获到 `OperationCanceledException` 且已不存活时静默退出（不记错误日志）；其余异常记录日志后执行 `CommitFinish`（`winner: 0`, `reason: 'error'`, `detail: err.Message`），提交成功才派发 `game_ended` 与 `game_shutdown('finished')`。

### 5.3 主循环核心伪代码（TypeScript）

仅表达控制流与提交点，细节以 5.2 为准：

```ts
async function runLoop(sid, gen, loopToken) {
  try {
    while (state === "Playing" && isLive(gen, loopToken)) {
      const player = board.currentPlayer,
        actor = actors[player];
      emit("turn_started", { sid, player });
      const snap = board.createSnapshot();
      const turn = beginTurn(loopToken, config.moveTimeoutMs); // linkedToken + 截止时间 + 起始时间戳
      const rejected = [];
      let invalidCount = 0;
      try {
        while (true) {
          let move;
          try {
            move = await turn.enforce(
              actor.requestMove(snap, turn.token, rejected),
            ); // 控制器侧截止 + 响应 loopToken
          } catch (e) {
            if (!isLive(gen, loopToken)) return;
            if (turn.isTimeout(e))
              return finishByCommit(sid, gen, opponent(player), "timeout");
            throw e; // 其他异常 → 外层 error 终局
          }
          const elapsedMs = turn.elapsed();
          if (turn.expired(elapsedMs))
            return finishByCommit(sid, gen, opponent(player), "timeout");
          if (!isLive(gen, loopToken)) return;

          let reason = board.canPlaceMove(move)
            ? null
            : "occupied_or_out_of_bounds";
          if (!reason) {
            const r = await runHook(
              "before_move",
              { player, ...move },
              loopToken,
            );
            if (!isLive(gen, loopToken)) return;
            if (r.block) reason = r.reason ?? "blocked_by_hook";
          }
          if (!reason) {
            const c = commitMove(gen, move); // _genLock 内：代际校验 + PlaceMove + 终局置 Finished/_lastEnd
            if (c.stale) return;
            if (c.result !== "Invalid") {
              emit("move_applied", { sid, player, ...move, elapsedMs });
              if (c.terminal) return publishEnd(sid, c.endInfo); // game_ended → EnsureSessionShutdown
              break; // 进入下一回合
            }
            reason = "occupied_or_out_of_bounds";
          }
          // HandleInvalid
          emit("invalid_move", { sid, player, ...move, reason });
          rejected.push(move);
          if (
            actor.type !== "human" &&
            ++invalidCount > config.maxAiInvalidRetries
          )
            return finishByCommit(
              sid,
              gen,
              opponent(player),
              "illegal_move",
              reason,
            );
        }
      } finally {
        turn.dispose();
      }
    }
  } catch (e) {
    if (isCancellation(e) && !isLive(gen, loopToken)) return;
    logError(e);
    await finishByCommit(sid, gen, 0, "error", String(e));
  }
}

// 非落子终局：_genLock 内校验代际且 state === 'Playing' 后置 Finished/_lastEnd；失败则静默返回，成功才 publishEnd
```

---

## 6. 悔棋策略与全场景边界表

`Board.Undo()` 保持原子性（每次仅退 1 步），`GameController.UndoAsync()` 依据双方 `Actor.Type`（`human` / `ai` / `remote`）决定回退步数。

**可悔步数**：下表中的步数条件一律基于 `undoable = moveCount - OpeningMoves.Length`（开局手顺不可被悔棋回退），且要求回退步数 `<= undoable`。

| 对局模式                          | 当前状态 / 回合                   | 可悔步数条件    | 决策结果                 | 说明                                                     |
| :-------------------------------- | :-------------------------------- | :-------------- | :----------------------- | :------------------------------------------------------- |
| 任意模式                          | `Idle` 或 `Finished`              | 任意            | **禁止**（返回 `false`） | 终局锁定不可悔棋                                         |
| 含联机对手（任一方为`remote`）    | `Playing`                         | 任意            | **禁止**（返回 `false`） | 联机模式默认不支持本地单方悔棋（未来如需可由协议层扩展） |
| 双机（AI vs AI）                  | `Playing`                         | 任意            | **禁止**（返回 `false`） | 双机观战/评测不支持悔棋                                  |
| 双人（Human vs Human）            | `Playing`                         | `undoable == 0` | **禁止**（返回 `false`） | 无可退步数                                               |
| 双人（Human vs Human）            | `Playing`                         | `undoable >= 1` | **退 1 步**              | 撤回上一手，轮到上一手玩家重下                           |
| 人机（Human vs AI / AI vs Human） | `Playing`，当前轮到 **Human**     | `undoable < 2`  | **禁止**（返回 `false`） | 含 AI 执黑先手第 1 步后玩家尚未落子的情况                |
| 人机（Human vs AI / AI vs Human） | `Playing`，当前轮到 **Human**     | `undoable >= 2` | **退 2 步**              | 撤回 AI 刚下的 1 步 + 玩家上 1 步，仍轮到玩家            |
| 人机（Human vs AI / AI vs Human） | `Playing`，当前轮到 **AI 思考中** | `undoable == 0` | **禁止**（返回 `false`） | AI 思考开局后第 1 步，无可退步数                         |
| 人机（Human vs AI / AI vs Human） | `Playing`，当前轮到 **AI 思考中** | `undoable >= 1` | **中断 AI 并退 1 步**    | 玩家刚落子反悔，撤回玩家那 1 步，重新轮到玩家            |

**悔棋执行顺序（两阶段校验：预检 + 停机复核，彻底消除 TOCTOU 竞态）**：

1. 获取 `_opLock`。
2. **阶段一（预检，不中断循环）**：通过 `Volatile.Read` **单次采样** `_state` 与 `preMoveCount = _board.MoveCount`，推算 `prePlayer = (preMoveCount % 2 == 0) ? 1 : 2`，查上表得出 `estimatedSteps`；不允许则直接返回 `false`。
3. 执行 `before_undo` 钩子（`payload` 与 `HookContext` 中的 `moveCount` / `currentPlayer` 必须复用第 2 步同一次采样值；`estimatedSteps` 为预估步数，实际步数以 `undo_performed` 为准）；任意钩子拦截则直接返回 `false`（**不中断当前回合，避免误打断 AI 思考**）。
4. **阶段二（安全停机）**：`await CancelCurrentLoopAsync()`（**不递增 `_sessionId`**）。此时已不存在能通过提交点的写者。
5. **停机后复核**：
   - 若 `_state != Playing`（执行钩子或停机瞬间旧循环已提交终局），直接返回 `false`，保持 `Finished`。
   - 重新查上表得出 `finalSteps`（若停机窗口内 AI 恰好提交了落子，则由预检的 1 步自动修正为 2 步，确保仍回到人类回合）。
   - 防御性兜底：若 `finalSteps <= 0`，执行 `StartLoop()` 重新拉起主循环后返回 `false`。
6. 循环调用 `finalSteps` 次 `_board.Undo()`；**任一次返回 `false` 视为内部不变量被破坏**：记录日志，按 3.2 统一不变量进入 `Finished(winner: 0, reason: 'error')` 并返回 `false`。
7. 派发 `undo_performed(finalSteps, _board.CreateSnapshot())`（携带**不变的 `_sessionId`**）。
8. 保持 `_state = Playing`，执行 `StartLoop()`（**不变的 `_sessionId`**、新的 `_loopGeneration`），返回 `true`。新回合重新开始单步计时（有意设计；如需限制通过 `before_undo` 钩子限定次数）。

---

## 7. 无头 Benchmark 运行支持

为满足多算法批量对弈基准测试需求，`GameController` 提供面向控制台的阻塞等待入口：

- `RunMatchToCompletionAsync(blackActor, whiteActor, config?, ct = default)`：
  - **前置校验与预取消拦截**：在获取 `_opLock` 之前，依次执行与 `StartNewGameAsync` 相同的参数校验、`_disposed` 预检与 `ct.ThrowIfCancellationRequested()`；随后通过 `_opLock.WaitAsync(ct)` 获取控制锁（等待被取消时未持有锁，不得 `Release`），并在锁内复检 `_disposed`。
  - **内部无锁开局复用（防重入死锁）**：严禁在持锁期间调用公开的 `StartNewGameAsync`，必须与其共享私有方法 `StartNewGameCoreAsync(black, white, config, onBeforeLoopStart)`，在确定 `mySessionId` 之后、`StartLoop()` 之前通过回调挂载订阅。
  - **事件驱动的完成信号**：不直接等待 `_loopTask`（`UndoAsync` 会替换 `_loopTask`，`ResignAsync` 会先结束 `_loopTask` 再派发 `game_ended`）。改用 `TaskCompletionSource<MatchSummary>(TaskCreationOptions.RunContinuationsAsynchronously)`：
    - 在 `_opLock` 临界区内、确定 `mySessionId` 之后且 `StartLoop()` 之前，同时挂载临时 `subscribe` 订阅与临时 `on('game_shutdown')` 钩子（严格按 `SessionId == mySessionId` 过滤）：
      - `subscribe` 收到 `move_applied` 时累计双方有效步数、总耗时与最大耗时（`double` 毫秒），并按序记录落子坐标；收到 `game_ended` 时构造并暂存 `pendingSummary`（某方有效落子数为 `0` 时其平均与最大耗时均为 `0`，防除零），**此时不完成 `tcs`**。
      - `on('game_shutdown')`：该钩子排在**本方法调用前已注册的所有** `game_shutdown` 钩子之后（之后再注册的钩子不受此保证）。收到 `'finished'` 时 `tcs.TrySetResult(pendingSummary)`，确保先前注册的棋谱/CSV 落盘等异步收尾完成后才返回；收到 `'aborted'` 或 `'disposed'` 时 `tcs.TrySetCanceled()`。
    - **订阅生命周期**：两个订阅句柄的 `Dispose()` 放在包裹整个方法（含后续 `await tcs.Task`）的最外层 `finally` 中，而不是仅包裹加锁阶段，防止连续跑数千局产生订阅泄漏，也防止提前注销导致收不到结果。
  - **优雅取消与停机后二次复核**：
    - 释放 `_opLock` 后，通过 `await tcs.Task.WaitAsync(ct)` 等待对局结束（**严禁**在 `ct.Register` 回调里无锁调用 `_turnCts?.Cancel()`）。
    - 正常完成时返回结构化 `MatchSummary`（胜负方、结束原因、错误详情、总步数、落子序列、黑方平均/最大耗时、白方平均/最大耗时）。
    - 因外部 `ct` 触发而捕获 `OperationCanceledException` 时：以**不带 `ct` 的** `_opLock.WaitAsync()` 获取锁（`ct` 已取消，带 `ct` 会立即抛出导致无法停机）；校验 `_disposed == 0 && _sessionId == mySessionId && _state == Playing` 后执行 `await CancelCurrentLoopAsync()`；**停机返回后再次复核 `_state == Playing`**，仅当仍为 `Playing` 时才派发 `game_aborted(abortReason: 'cancelled')`、调用 `EnsureSessionShutdownAsync(mySessionId, 'aborted')` 并将 `_state` 置为 `Idle`。无论停机窗口内是否已自然终局，均抛出 `OperationCanceledException`（调用方取消优先）。
  - **并行 Benchmark**：每局并行对弈使用独立的 `GameController` 与独立的 AI 引擎上下文，C 引擎不得依赖进程级全局可变状态。

---

## 8. 移交 `actor-and-interop.md` 的契约约束

以下约束由本层的正确性依赖，必须在第 4 步设计中落实：

1. **`IActor.RequestMoveAsync(BoardSnapshot snapshot, IReadOnlyList<Coord> rejectedMoves, int? timeBudgetMs = null, CancellationToken ct = default)`** 返回 `Coord`；`rejectedMoves` 为本回合已被拒绝的坐标，Actor 不得再次返回；`timeBudgetMs` 为本回合剩余时间预算（不限时为 `null`）。
2. **单次调用无状态**：Actor 决策只依赖传入快照，不得依赖跨调用缓存的盘面状态（悔棋、重开后快照会回退）；如需置换表等跨调用缓存，必须以快照内容校验其有效性。
3. **快照只读**：原生引擎入口接收标准 `15×15` 紧密盘面只读指针（如 C 的 `const uint8_t* cells`，长度固定 `225`，取值 `0/1/2`，不依赖 `Board` 内部存储布局），入口先转换并复制到引擎私有工作缓冲区（如更宽哨兵数组或 4 方向位棋盘）再搜索，严禁原地 make/unmake（同一回合的重试会复用同一快照）。
4. **协作取消**：C 引擎必须周期性轮询 `cancelFlag` 并尽快返回；控制器虽有强制截止兜底，但未响应取消的原生线程会持续占用 CPU，影响后续对局与 Benchmark 计时。
5. **`HumanActor`** 内部的 `TaskCompletionSource` 必须使用 `TaskCreationOptions.RunContinuationsAsynchronously`，避免 `_turnCts.Cancel()` 时在调用者线程上同步执行主循环续体。
6. **引擎可重入**：同一进程内可存在多个并行对局的引擎上下文。
