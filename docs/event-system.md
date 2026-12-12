# 事件系统详细设计（参考 `pi` 三层事件架构）

## 1. 设计目标与 `pi` 模式核心思想

本项目的事件系统直接对标 `pi`（`pi-coding-agent`）的三层事件架构，将不同职责的通信场景彻底拆开，避免把“只读通知”、“流程拦截”和“外围扩展通信”混在同一个总线里：

| 机制 | `pi` 原型 | 本项目接口 | 核心定位 | 能否拦截/修改主流程 |
| :--- | :--- | :--- | :--- | :---: |
| **1. 只读事件流** | `session.subscribe(fn)` | `controller.subscribe(fn)` | 广播核心状态变更，消费方通过 `switch (event.type)` 分发 | **不能**（纯只读观察） |
| **2. 生命周期拦截钩子** | `pi.on(hook, fn)` | `controller.on(hook, fn)` | 挂载到对局循环关键节点，带上下文 `ctx`，可拦截或阻止执行 | **能**（返回 `{ block: true }`） |
| **3. 跨模块 Pub/Sub 总线** | `pi.events.on / emit` | `controller.events.on / emit` | 外围模块间的松耦合自定义频道通信（不污染核心事件类型） | **不能**（纯消息传递） |

所有注册方法统一返回取消订阅函数 `unsubscribe: () => void`（C# 中为 `IDisposable`），防止 UI 销毁或 Benchmark 切换时产生内存泄漏。

---

## 2. 机制一：`subscribe` — 统一只读事件流（State / UI / Benchmark）

面向 **UI 渲染层（MAUI / Web）、Benchmark 统计器、棋谱录制器**。消费方只订阅一个入口，在回调中通过 `switch (event.type)` 统一处理所有核心状态变更。

### 2.1 公共元数据与消费协议
所有核心事件均为**不可变只读结构**，统一携带：
- `type`：事件唯一字面量标识（用于 `switch` 分发）。
- `seq`：控制器级全局递增序号（跨局单调递增），用于与 `GetStateSnapshot().Seq` 对齐去重。
- `sessionId`：所属对局递增版本号。**仅在开启新局（`StartNewGame` / `Reset` / `RunMatch`）时递增，同一局内悔棋（`Undo`）不改变 `sessionId`**。
- `timestamp`：事件产生时的单调时钟时间戳（毫秒；C# 落地使用 `Environment.TickCount64`，零分配且不受系统校时回拨影响）。

**消费端局号过滤规则**：`game_started` 是唯一的局号推进事件。消费方收到 `game_started` 且 `event.sessionId > activeSessionId` 时推进 `activeSessionId`，并**以空棋盘 + `openingMoves` 完整重建视图**（清除上一局棋子、高亮与胜利连线）；对于其余事件，若 `event.sessionId != activeSessionId` 则直接丢弃（屏蔽旧局滞后事件）。

**中途订阅 / 页面重建 / 断线重连恢复协议**：
1. 先调用 `subscribe`，将收到的事件暂存到缓冲区；
2. 再调用 `controller.GetStateSnapshot()`，以快照的 `SessionId` 作为 `activeSessionId`，按 `Board` / `End` / `Config` 完整渲染；
3. 回放缓冲区及后续事件：**丢弃 `seq <= snapshot.Seq` 的事件**，其余事件按上述局号过滤规则处理。

**事件处理幂等要求**：快照可能已包含 `seq > snapshot.Seq` 的事件所对应的状态（状态变更先于事件派发），因此消费方的处理必须幂等：`move_applied` 按坐标覆盖绘制、`undo_performed` 以携带的快照整体重绘、`game_started` 整体重建、`game_ended` 覆盖结算显示。

### 2.2 全量核心事件契约

| 事件 `type` | 触发时机 | 专属字段 |
| :--- | :--- | :--- |
| `game_started` | 开新局或重开初始化完成、`_state` 已置为 `Playing` 后、启动主循环前（保证订阅者回调中读到 `State == Playing`）。**消费方必须据此完整重建视图** | `previousSessionId`（无前局为 `0`）, `blackName`, `whiteName`, `blackType`, `whiteType`, `rule`, `openingMoves`, `moveTimeoutMs?`, `isReset` |
| `turn_started` | 每个新回合开始、首次向当前 `Actor` 发起 `RequestMove` 之前（同一回合内非法落子重试不重复派发；开局手顺不派发） | `player` (`1\|2`), `actorType` (`human\|ai\|remote`), `moveCount` |
| `move_applied` | 落子提交成功后（终局前必发，确保 UI 渲染最后一子；开局手顺不派发） | `player`, `move` (`Coord`), `moveCount`, `elapsedMs`（浮点毫秒 `double`，保留亚毫秒精度） |
| `invalid_move` | `Board.CanPlaceMove` / `Board.PlaceMove` 校验不通过或被 `before_move` 钩子拦截时 | `player`, `move` (`Coord`), `reason` |
| `undo_performed` | `UndoAsync` 成功回退棋盘后 | `steps` (`1\|2`), `snapshot`（回退后的只读 `BoardSnapshot`） |
| `game_ended` | 五连胜出、满盘平局、认输、单步超时、黑棋禁手、非人类（AI/Remote）非法落子判负或不可恢复异常后 | `winner` (`0`平/无胜者/`1`黑/`2`白), `reason` (`five_in_a_row\|draw\|resign\|timeout\|forbidden\|illegal_move\|error`), `winningLine`, `totalMoves`, `detail?` |
| `game_aborted` | 未终局的活跃局被强行中止时，在该局 `game_shutdown` 之前派发：被 `StartNewGame` / `Reset` 取代（`restarted`）、`RunMatch` 被外部 `ct` 取消（`cancelled`）、控制器销毁（`disposed`） | `abortReason` (`restarted\|cancelled\|disposed`), `totalMoves` |

每个已启动的 `sessionId` 在事件流中**恰好以 `game_ended` 或 `game_aborted` 之一结束**。

### 2.3 事件类型定义（TypeScript 概念）

```ts
type ActorType = 'human' | 'ai' | 'remote';
type RuleKind = 'freestyle' | 'standard' | 'renju';
type EndReason = 'five_in_a_row' | 'draw' | 'resign' | 'timeout' | 'forbidden' | 'illegal_move' | 'error';
type AbortReason = 'restarted' | 'cancelled' | 'disposed';
type Meta = { seq: number; sessionId: number; timestamp: number };

type GameEvent = Meta & (
  | { type: 'game_started'; previousSessionId: number; blackName: string; whiteName: string; blackType: ActorType; whiteType: ActorType; rule: RuleKind; openingMoves: readonly Coord[]; moveTimeoutMs?: number; isReset: boolean }
  | { type: 'turn_started'; player: 1 | 2; actorType: ActorType; moveCount: number }
  | { type: 'move_applied'; player: 1 | 2; row: number; col: number; moveCount: number; elapsedMs: number }
  | { type: 'invalid_move'; player: 1 | 2; row: number; col: number; reason: string }
  | { type: 'undo_performed'; steps: number; snapshot: BoardSnapshot }
  | { type: 'game_ended'; winner: 0 | 1 | 2; reason: EndReason; winningLine: readonly Coord[]; totalMoves: number; detail?: string }
  | { type: 'game_aborted'; abortReason: AbortReason; totalMoves: number }
);
```

---

## 3. 机制二：`on` — 生命周期拦截钩子（Interceptable Hooks）

对标 `pi.on()`，挂载在 `GameController` 主循环的关键决策点上。处理器接收 `(payload, ctx)`，支持异步执行，并可通过返回 `{ block: true, reason }` **阻止当前动作执行**，从而在不修改 `GameController` 核心代码的前提下扩展业务规则。

### 3.1 核心拦截钩子清单

| 钩子名称 | 触发位置 | 入参 `payload` | 返回控制结果 | 典型应用 |
| :--- | :--- | :--- | :--- | :--- |
| `before_game_start` | 开新局或重开时重置棋盘并落入开局手顺后、派发 `game_started` 与启动主循环前 | `blackInfo`, `whiteInfo`（只读 `ActorDescriptor(Name, Type)`，不暴露可变 `IActor` 实例）, `config`, `isReset` | `void` (`ValueTask`) | 插件重置每局计数（如悔棋次数归零、打开本局棋谱缓冲区） |
| `before_move` | `Actor` 返回坐标且通过 `Board.CanPlaceMove(coord)` 基础合法性校验后、落子提交前（**保证传给钩子的 `move` 位于 `0..14` 且对应格为空位**） | `player`, `move` (`Coord`), `moveCount` | `HookResult` (`{ block?: boolean; reason?: string }`) | 单点落子约束：首手限天元、指定开局的落点范围限制、教学禁区、防作弊拦截。**注意**：三手交换、五手 N 打等需要交换执子方或提交多个候选点的开局规则无法用本钩子表达，留待后续独立的开局协议设计 |
| `before_undo` | 悔棋策略阶段一预检通过后、中断循环回退棋盘前（`payload` 与 `ctx` 中的 `moveCount`/`currentPlayer` 复用阶段一同一次 `Volatile.Read` 采样结果，保证两者一致） | `estimatedSteps`, `currentPlayer`, `moveCount` | `HookResult` (`{ block?: boolean; reason?: string }`) | 扩展“每局最多悔棋 3 次”等外围规则，无需改控制器核心（注：`estimatedSteps` 为预检步数，实际回退步数以 `undo_performed` 为准） |
| `game_shutdown` | 对局进入 `Finished`；或中途被 `Reset` / `StartNewGame` 强行中止、`RunMatch` 被外部 `ct` 取消（以上为 `aborted`，且在对应 `game_aborted` 事件之后）；或控制器 `DisposeAsync` 时 | `sessionId`, `shutdownReason` (`'finished' \| 'aborted' \| 'disposed'`), `endReason?` | `void` (`ValueTask`) | 清理资源、落盘保存棋谱或统计日志。**强保证：每个已启动的 `sessionId` 有且仅有一次 `game_shutdown`** |

### 3.2 `HookContext` 上下文与 `HookResult` 契约（对标 `pi` Extension Context）

所有 `on` 处理器除接收专属 `payload` 外，统一接收零分配只读上下文 `ctx: HookContext`（C# `readonly record struct`），使扩展插件无需持有 `GameController` 或 `Board` 的可变引用即可完成校验与外围联动：

| 字段 / 方法 | 类型（C#） | 说明 |
| :--- | :--- | :--- |
| `SessionId` | `long` | 当前对局局号 |
| `State` | `ControllerState` | 触发钩子时的控制器状态确定值：`before_game_start` 固定为 `Idle`（即将进入 `Playing` 前）；`before_move` / `before_undo` 为 `Playing`；`game_shutdown` 按来源分别为 `Finished`（`finished`）、`Playing`（`aborted`）或销毁前状态（`disposed`） |
| `MoveCount` | `int` | 当前棋盘已落子数 |
| `CurrentPlayer` | `int` | 当前执子方（`1` 黑 / `2` 白） |
| `GetBoardSnapshot()` | `Func<BoardSnapshot>` | 惰性获取只读棋盘快照（仅当钩子实际调用时才拷贝；由 `Board` 内部轻量锁保障线程安全，即使在 `before_undo` 阶段调用也不会与后台落子发生撕裂） |
| `Events` | `ICustomEventBus` | 暴露第三层跨模块总线，允许钩子在拦截时直接向 `ui:toast`、`rule:warning` 等频道广播提示 |
| `CancellationToken` | `CancellationToken` | `before_move` 透传主循环启动时捕获的 `loopToken`（供异步钩子响应中断）；其余在 `_opLock` 临界区内串行执行的 `before_game_start`、`before_undo`、`game_shutdown` 统一透传 `CancellationToken.None` |

- **`HookResult`（零分配值类型）**：
  - C# 实现为 `readonly record struct HookResult(bool IsBlocked, string? Reason = null)`，提供静态成员 `HookResult.Allow` 与工厂方法 `HookResult.Block(string reason)`（属性名使用 `IsBlocked`，避免与工厂方法 `Block` 同名导致 CS0102 编译错误）。
  - `default(HookResult)` 等价于 `HookResult.Allow`。

### 3.3 执行与短路规则
- 同一钩子允许注册多个处理器，按注册顺序依次执行（`await`）。
- 对于可拦截钩子（`before_move`、`before_undo`），只要**任意一个处理器**返回拦截，立即**短路中止**后续处理器与目标动作：
  - `before_move` 被拦截：不执行落子提交，按 [game-controller.md](./game-controller.md) 5.2 的 `HandleInvalid` 子流程处理（派发 `invalid_move`；`HumanActor` 同一回合内重试且不重发 `turn_started`、不重置超时倒计时；非人类计入连续非法次数，超限判负）。钩子耗时计入本回合单步时限，钩子必须保持轻量。
  - `before_undo` 被拦截：`UndoAsync` 直接返回 `false`，不中断当前回合。

### 3.4 概念伪代码（TypeScript）

```ts
// 示例：不修改 GameController 核心，外部挂载“每局最多悔棋 3 次”规则
let undoUsed = 0;
controller.on('before_game_start', () => { undoUsed = 0; });

// 钩子只做校验，不在此处扣减次数（避免后续其他钩子拦截时产生副作用）
controller.on('before_undo', (_payload, ctx) => {
  if (undoUsed >= 3) {
    const reason = '本局悔棋次数已达上限（3次）';
    ctx.events.emit('ui:toast', { level: 'warn', message: reason });
    return { block: true, reason };
  }
});

// 在确认悔棋实际生效后再累加计数
controller.subscribe((event) => { if (event.type === 'undo_performed') undoUsed++; });
```

---

## 4. 机制三：`events.on` / `events.emit` — 跨模块自定义总线（Pub/Sub Bus）

对标 `pi.events`，提供进程内共享的松耦合自定义频道总线，供外围模块在**互不直接依赖（无相互引用）**的前提下交换扩展数据。

- **频道命名规范**：强制采用 `<module>:<event_name>` 冒号分段命名，避免频道冲突。
- **典型频道示例**：
  - `ai:search_progress`：AI 引擎周期性推送当前搜索深度、最佳候选点与评估分 → UI 调试面板监听并绘制热力图（正常对弈 UI 可完全不监听）。
  - `benchmark:game_completed`：Benchmark 每跑完一局推送统计摘要 → 进度条组件或 CSV 导出器独立消费。
  - `ui:sound_request`：音效触发频道，解耦界面逻辑与音频播放器。
- **类型约定**：自定义总线传输的数据在接口层为通用载荷（TS 为 `unknown`，C# 为 `object`），由各频道的发送方与订阅方自行约定结构并做类型断言/校验，**绝不污染核心 `GameEvent` 联合类型**。

```ts
controller.events.emit('ai:search_progress', { depth: 6, bestMove: { row: 7, col: 7 }, score: 1200 });
const off = controller.events.on('ai:search_progress', (data) => { /* 断言为约定结构后更新调试覆盖层 */ });
```

---

## 5. `emit` 派发保障、异常策略与防死锁约定

1. **派发前快照隔离**：`subscribe` 与 `events.on` 的监听器集合在遍历派发前必须先做浅拷贝快照（或使用不可变数组拷贝），防止监听器在回调内调用 `unsubscribe()` 导致集合修改异常。
2. **异常隔离与明确默认策略**：
   - `subscribe` 与 `events.emit` 中单个消费者抛出异常时，必须捕获并转交统一错误日志，**不得影响其他订阅者，也不得中断 `GameController` 主循环**。
   - `on` 生命周期钩子异常分流：
     - 若异常为 `OperationCanceledException` 且透传的 `ctx.CancellationToken.IsCancellationRequested == true`（控制器主动取消引发的正常中断），直接向上透传给控制器按正常取消流程静默处理，**不计入钩子异常日志**；
     - 对于**可拦截钩子**（`before_move`、`before_undo`）抛出的其他未预期异常，由 `HookErrorPolicy` 控制（**默认 `FailOpen`：记录错误日志并放行当前处理器，继续执行后续处理器与主流程**；严格合规/防作弊场景可配置为 `FailClosed`，此时视为返回 `HookResult.Block("hook_exception")`）；
     - 对于**通知型钩子**（`before_game_start`、`game_shutdown`，无 `HookResult` 返回值），无论 `HookErrorPolicy` 为何值，均始终隔离异常并记录错误日志，继续执行后续处理器，**绝不阻断对局启动或关闭生命周期**。
3. **严格保序**：核心只读流 `subscribe` 遵循状态机因果链同步按序派发，`seq` 严格递增：
   - 新局：`game_started` → `turn_started` → `move_applied` →（若终局）`game_ended`。
   - 中止后开新局 / 重开：（旧局）`game_aborted` →（新局）`game_started` → `turn_started` → …
4. **防死锁重入禁令（Re-entrancy Rule）**：
   - `subscribe` 回调、`events.on` 回调以及所有 `on` 生命周期钩子均在 `GameController` 主循环或 `_opLock` 临界区内执行。
   - **严禁**在任何回调/钩子内部同步调用并 `await` 控制器的写操作（`StartNewGameAsync`、`ResetAsync`、`UndoAsync`、`ResignAsync`、`RunMatchToCompletionAsync`、`DisposeAsync`），否则会触发 `_opLock` 重入死锁或自等待死锁。控制器通过 `AsyncLocal` 标记检测此类调用并直接抛出 `InvalidOperationException`。
   - 若业务逻辑需要在收到事件后触发控制指令（例如 `game_ended` 后自动重开），必须通过异步脱钩派发（如 `Task.Run(...)` 或 UI 主线程调度器 `Dispatcher.Dispatch(...)`）。
   - 回调与钩子必须保持轻量：控制器等待旧循环退出有宽限期（`LoopExitGraceMs`），长期阻塞的回调会导致旧循环被放弃并记录 `loop_abandoned` 错误。
5. **销毁清理**：`GameController.DisposeAsync()` 在派发 `game_aborted('disposed')` 与 `game_shutdown` 之后，清空所有 `subscribe`、`on` 与 `events.on` 监听器引用，防止长生命周期对象导致内存泄漏。

---

## 6. C# (.NET) 落地映射规范

| 设计概念 | C# (.NET) 对应实现方式 |
| :--- | :--- |
| `GameEvent` 判别联合 | `abstract record GameEvent(long Seq, long SessionId, long TimestampMs)` + `sealed record` 子类；`TimestampMs` 使用 `Environment.TickCount64`；`MoveAppliedEvent.ElapsedMs` 使用 `double`（`Stopwatch.GetElapsedTime(...).TotalMilliseconds`，防止极速 C 引擎 Benchmark 统计截断为 0）；`WinningLine` / `OpeningMoves` 使用 `ImmutableArray<Coord>`，**一律使用 `ImmutableArray<Coord>.Empty` 表示空集合，禁止出现 `default`（`IsDefault` 状态枚举时会抛异常）**；消费方用 `switch (ev)` 模式匹配分发 |
| `subscribe` / `on` / `events.on` 返回值 | 返回 `IDisposable`，调用 `Dispose()` 即取消注册（支持幂等多次调用，事件系统被清空后调用亦安全） |
| `before_move` / `before_undo` 钩子 | 通过开放钩子原语 `IEventSystem.RegisterHook(InterceptableHook<TPayload>, Func<TPayload, HookContext, ValueTask<HookResult>>)` 注册（内置描述符位于 `GameHooks.BeforeMove` / `GameHooks.BeforeUndo`），其中 `HookResult` 为 `readonly record struct HookResult(bool IsBlocked, string? Reason = null)` |
| `before_game_start` / `game_shutdown` 钩子 | 通过开放钩子原语 `IEventSystem.RegisterHook(NotificationHook<TPayload>, Func<TPayload, HookContext, ValueTask>)` 注册（内置描述符位于 `GameHooks.BeforeGameStart` / `GameHooks.GameShutdown`），规避 `CA1716` 保留关键字 `On` 并允许无需修改 `IEventSystem` 接口即可扩展新钩子 |
| `events.on / emit` 类型安全增强 | 底层总线接口 `ICustomEventBus` 在 C# 中精简为 `Subscribe(string, Action<object?>)` 与 `Emit(string, object?)` 两个原语（规避 `CA1716` 保留关键字 `On`），并通过 `CustomEventBusExtensions` 提供面向 `EventChannel<T>(string Name)` 的强类型扩展方法，确保所有实现共享一致的路由与类型校验语义 |
| 回调线程 | 事件系统保持**零 UI 框架依赖、线程无关**；回调线程**不确定**（`game_started` / `undo_performed` 等在发起指令的线程上派发，`move_applied` 等在线程池上派发），MAUI / Blazor 订阅者自行切回主线程刷新（如 `MainThread.BeginInvokeOnMainThread`） |
