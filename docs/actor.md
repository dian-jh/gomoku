# Actor 层架构与详细设计

## 1. 模块定位与分层架构

`Actor` 层是位于 `GameController` 与具体决策来源（UI 人类输入、本地 AI 算法、未来网络对手）之间的**薄整合层（Adapter / Strategy Layer）**。

其核心价值在于**消解异构性**：将不同形态的落子来源统一封装为相同的异步 Pull 接口 `IActor`，使 `GameController` 只需按回合循环调用 `RequestMoveAsync`，无需关心对面是人类点击、C# 基线算法还是原生 C11 引擎。

```text
+-----------------------------------------------------------------------+
|                      GameController 层 (裁判)                          |
|    只依赖 IActor.RequestMoveAsync(snapshot, rejectedMoves, timeBudgetMs, ct) |
+----------------------------------+------------------------------------+
                                   | 统一异步 Pull 调用
                                   v
+-----------------------------------------------------------------------+
|                              Actor 层                                 |
|  +-----------------------+       +---------------------------------+  |
|  |      HumanActor       |       |            AIActor              |  |
|  |  Push -> Pull 信箱    |       |  线程调度 / 单槽门闩 / 取消桥接  |  |
|  |  (TCS 桥接 UI 点击)   |       +----------------+----------------+  |
|  +-----------+-----------+                        | 组合 (策略模式)   |
|              ^                                    v                   |
|              | TrySubmitMove       +-------------------------------+  |
|        [ UI / View 层 ]            |     ISearchEngine (插槽)      |  |
|                                    |  - C# 基线算法 (MVP)          |  |
|  +-----------------------+         |    (Random / Greedy)          |  |
|  | RemoteActor (MVP占位) |         |  - NativeSearchEngine (C ABI) |  |
|  +-----------------------+         +---------------+---------------+  |
+----------------------------------------------------|------------------+
                                                     | P/Invoke (LibraryImport)
                                                     | EngineSafeHandle + cancelFlag
                                                     v
                                     +-------------------------------+
                                     |      C11 原生动态库引擎       |
                                     |  gomoku_engine (.dll / .so)   |
                                     |  create / search / destroy    |
                                     +-------------------------------+
```

### 1.1 职责边界

| 维度 | 明确负责 | 明确不负责 |
| :--- | :--- | :--- |
| **核心职责** | 封装具体决策者的落子获取方式，向上暴露统一 `IActor` 接口 | 不维护棋盘状态、不修改 `Board`、不判定五连或禁手 |
| **输入适配** | 将 UI 推事件（`HumanActor`）或后台计算（`AIActor`）转换为可取消的 `Task<Coord>` | 不感知对局模式（人人/人机/双机）、不决定悔棋步数 |
| **并发与取消** | 响应 `CancellationToken` 及时退出；保护底层引擎不被取消滞后导致的重入破坏 | 不自行决定单步超时判负（超时由 `GameController` 强制裁定） |
| **后端隔离** | 通过 `ISearchEngine` 将 `AIActor` 调度壳与具体语言/算法解耦 | 不在 `Actor` 顶层契约中绑定特定语言（C11 / C#）的 P/Invoke 或实现细节 |

### 1.2 生命周期与所有权规则

- **谁创建，谁释放**：`GameController` 对 `IActor` 仅**借用、不拥有**（`ResetAsync()` 会复用同一对 `IActor`，控制台 Benchmark 也会跨数千局复用同一 `AIActor` 实例）。
- `GameController.DisposeAsync()` **不会**释放传入的 `IActor`。
- 持有非托管句柄、原生引擎上下文或后台资源的 `IActor` / `ISearchEngine` 实现应自行实现 `IDisposable`（或 `IAsyncDisposable`），由外部装配层（UI 页面生命周期或 Benchmark 宿主）在不再使用后统一释放。

---

## 2. 核心接口与通用契约

### 2.1 类型定义（C#）

```csharp
public enum ActorType
{
    Human,
    Ai,
    Remote
}

/// <summary>
/// 供事件系统与快照只读暴露的参与者元数据，避免向钩子或订阅者泄漏可变 IActor 实例。
/// </summary>
public sealed record ActorDescriptor(string Name, ActorType Type);

public interface IActor
{
    /// <summary>展示名称（用于 UI 显示、棋谱记录与 Benchmark 报表），非空。</summary>
    string Name { get; }

    /// <summary>参与者类型，GameController 据此决定悔棋策略与非法落子容忍策略。</summary>
    ActorType Type { get; }

    /// <summary>
    /// 基于只读盘面快照异步请求下一步落子坐标。
    /// </summary>
    /// <param name="snapshot">当前回合的只读棋盘快照，严禁原地修改其底层网格。</param>
    /// <param name="rejectedMoves">本回合已被裁判或 before_move 钩子拒绝的坐标列表，Actor 不得再次返回。</param>
    /// <param name="timeBudgetMs">可选的本回合剩余时间预算（毫秒），不限时为 null；供迭代加深 AI 做软时间管理，避免触碰硬超时。</param>
    /// <param name="ct">回合复合取消令牌（同时绑定外部中断与单步超时）。</param>
    /// <returns>0..14 范围内的逻辑坐标。</returns>
    Task<Coord> RequestMoveAsync(
        BoardSnapshot snapshot,
        IReadOnlyList<Coord> rejectedMoves,
        int? timeBudgetMs = null,
        CancellationToken ct = default);
}
```

### 2.2 所有 `IActor` 实现必须遵守的 5 条不变量

1. **单次调用无状态（Snapshot 为唯一真相）**：
   - `GameController` 在悔棋（`UndoAsync`）或重开（`ResetAsync`）时不会向 `IActor` 发送状态回退通知，仅取消当前 `ct` 并在下一次调用传入新的 `BoardSnapshot`。
   - `IActor` 决策必须完全基于当次传入的 `snapshot`。若底层引擎内部维护置换表（TT）或增量评估状态，必须自行依据 `snapshot` 内容（如 `MoveCount`、盘面哈希）校验并同步，不得假设盘面单调递增。
2. **快照只读**：
   - `snapshot.Cells`（`ReadOnlyMemory<byte>`，标准 `15×15` 紧密行主序，长度固定 `225`，取值 `0/1/2`）在同一回合的非法重试中会被 `GameController` 复用。任何实现严禁通过指针强转原地修改其内存。
3. **遵守 `rejectedMoves` 排除集**：
   - 同一回合内，若某坐标被 `Board.CanPlaceMove` 或 `before_move` 钩子拒绝，`GameController` 会将其加入 `rejectedMoves` 并在不重置超时计时器的前提下再次调用 `RequestMoveAsync`。
   - 非人类 `Actor`（尤其是确定性 AI）必须将 `rejectedMoves` 作为本步禁选点，否则在 `MaxAiInvalidRetries > 0` 时会反复返回同一点并最终被判 `illegal_move` 负。
4. **取消异常语义**：
   - 当传入的 `ct` 触发取消时，`RequestMoveAsync` 应尽快结束并抛出 `OperationCanceledException`（且关联该 `ct`）。
   - `GameController` 会结合内部状态区分“外部中断（静默退出）”与“单步超时（判对方胜）”。
5. **非取消异常语义**：
   - 任何**非 `ct` 触发的异常**（如原生库加载失败、引擎返回内部错误、网络断连或底层 `HttpClient` 自身超时）必须如实向上抛出，不得静默吞掉或伪装成外部取消；`GameController` 捕获后按 `reason: 'error'` 安全终局，避免状态机假死在 `Playing`。

### 2.3 与 `GameController` 两层循环的交互时序

```text
GameController (线程池主循环)                        IActor (Human / AI)
  │
  ├─ 1. emit(turn_started)
  ├─ 2. snapshot = Board.CreateSnapshot()
  ├─ 3. 创建回合 linkedCts (loopToken + MoveTimeoutMs)
  │
  ├─ [内层重试循环] ───────────────────────────────► RequestMoveAsync(snapshot, linkedCts.Token, rejectedMoves)
  │                                                      │
  │                                                      ├─ HumanActor: 挂载 TCS，等 UI 调 TrySubmitMove
  │                                                      └─ AIActor:    抢占单槽门闩，线程池调用 ISearchEngine
  │                                                      │
  │  ◄──────────────────── 返回 Coord ───────────────────┘
  ├─ 4. 校验耗时 (elapsedMs >= MoveTimeoutMs -> 超时判负)
  ├─ 5. Board.CanPlaceMove + before_move 钩子
  │     ├─ 合法 -> CommitMove -> emit(move_applied) -> 进入下一回合
  │     └─ 非法 -> emit(invalid_move), rejectedMoves.Add(coord)
  │           ├─ Human: 继续内层循环（复用 snapshot 与剩余时间）
  │           └─ 非 Human: 超 MaxAiInvalidRetries 判负；否则带新 rejectedMoves 重试
```

---

## 3. `HumanActor` 详细设计（Push → Pull 适配器）

### 3.1 设计原则

`HumanActor` 是一个**有意保持极薄的适配器**，仅负责把 UI 层的被动点击事件（Push）翻译为 `GameController` 所需的异步任务（Pull）：

- **不做输入预缓冲**：仅在 `RequestMoveAsync` 活跃挂起期间消费点击；非己方回合、对局未开始或已结束时的点击一律丢弃，防止玩家在 AI 思考期间误触导致轮到自己时自动落子。
- **不做棋盘合法性校验**：点击坐标是否越界或已有棋子统一由 `GameController` 校验并派发 `invalid_move`，保持规则判定单一事实来源（SSOT）。

### 3.2 内部状态与公开成员

| 成员 | 类型 | 访问性 | 说明 |
| :--- | :--- | :--- | :--- |
| `Name` | `string` | `public get` | 构造时传入（空白字符抛 `ArgumentException`） |
| `Type` | `ActorType` | `public get` | 恒返回 `ActorType.Human` |
| `IsWaitingForInput` | `bool` | `public get` | `Volatile.Read(ref _pendingTcs) != null`，供 UI 控制落子预览光标或交互高亮 |
| `_pendingTcs` | `TaskCompletionSource<Coord>?` | `private` | 当前挂起的等待信箱，`null` 表示当前未轮到本 `HumanActor` |

### 3.3 方法契约

| 方法签名 | 行为与边界约束 |
| :--- | :--- |
| `Task<Coord> RequestMoveAsync(BoardSnapshot snapshot, IReadOnlyList<Coord> rejectedMoves, CancellationToken ct = default)` | 1. 若 `ct.IsCancellationRequested`，直接返回 `Task.FromCanceled<Coord>(ct)`。<br>2. 创建 `new TaskCompletionSource<Coord>(TaskCreationOptions.RunContinuationsAsynchronously)`。<br>3. 使用 `Interlocked.CompareExchange(ref _pendingTcs, tcs, null)` 原子挂载；**若返回值非 `null`（存在未完成的并发调用），抛出 `InvalidOperationException`**（违反单回合串行契约）。<br>4. 注册 `ct.Register(...)`：触发时原子清除 `_pendingTcs`（仅当仍等于当前 `tcs`）并调用 `tcs.TrySetCanceled(ct)`。<br>5. 挂载清理逻辑确保 `tcs.Task` 无论以何种方式完成时均 `Dispose()` 该 `CancellationTokenRegistration`，防止长局内存泄漏。 |
| `bool TrySubmitMove(Coord coord)` | 1. 通过 `Interlocked.Exchange(ref _pendingTcs, null)` 原子取出并清空当前信箱。<br>2. 若取出为 `null`（未挂起），直接丢弃并返回 `false`。<br>3. 调用并返回 `tcs.TrySetResult(coord)`（若恰好与 `ct` 取消竞争且已被取消，返回 `false`）。 |

### 3.4 关键并发与边界场景

| 场景 | 行为保障 |
| :--- | :--- |
| **轮到 AI 时玩家点击棋盘** | `_pendingTcs == null`，`TrySubmitMove` 直接返回 `false`，无副作用 |
| **玩家双击/快速连点同一位置** | 第一次 `Interlocked.Exchange` 取出 `tcs` 并置 `null`；第二次取出 `null` 返回 `false`，不会重复触发 |
| **点击与悔棋/重开/超时同时发生** | `TrySubmitMove` 的 `Interlocked.Exchange` 与取消回调的 `Interlocked.CompareExchange` 原子互斥，胜出方完成 `tcs`，落败方安全返回 `false` |
| **主循环续体线程安全** | `TaskCreationOptions.RunContinuationsAsynchronously` 确保 `GameController` 调用 `_turnCts.Cancel()` 或 UI 线程调用 `TrySubmitMove()` 时，不会在调用者线程上同步执行主循环后续代码，彻底避免死锁 |
| **双人本地对弈（Human vs Human）UI 路由** | 两种方式均安全：<br>1. 推荐：UI 依据 `turn_started` 事件的 `player` 字段将点击路由到对应方的 `HumanActor.TrySubmitMove(coord)`；<br>2. 兼容：依次调用黑/白 `HumanActor.TrySubmitMove(coord)`，非当前回合一方必然返回 `false` 不会串台 |

### 3.5 C# 参考实现骨架

```csharp
public sealed class HumanActor : IActor
{
    private TaskCompletionSource<Coord>? _pendingTcs;

    public HumanActor(string name = "Human")
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Actor name cannot be empty.", nameof(name));
        Name = name;
    }

    public string Name { get; }
    public ActorType Type => ActorType.Human;
    public bool IsWaitingForInput => Volatile.Read(ref _pendingTcs) is not null;

    public Task<Coord> RequestMoveAsync(
        BoardSnapshot snapshot,
        IReadOnlyList<Coord> rejectedMoves,
        CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested)
            return Task.FromCanceled<Coord>(ct);

        var tcs = new TaskCompletionSource<Coord>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _pendingTcs, tcs, null) is not null)
            throw new InvalidOperationException("HumanActor already has a pending move request.");

        if (ct.CanBeCanceled)
        {
            var reg = ct.Register(static state =>
            {
                var (self, pending, token) = ((HumanActor, TaskCompletionSource<Coord>, CancellationToken))state!;
                if (Interlocked.CompareExchange(ref self._pendingTcs, null, pending) == pending)
                    pending.TrySetCanceled(token);
            }, (this, tcs, ct));

            _ = tcs.Task.ContinueWith(
                static (_, state) => ((CancellationTokenRegistration)state!).Dispose(),
                reg,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        return tcs.Task;
    }

    public bool TrySubmitMove(Coord coord)
    {
        var tcs = Interlocked.Exchange(ref _pendingTcs, null);
        return tcs is not null && tcs.TrySetResult(coord);
    }
}
```

---

## 4. `AIActor` 与 `ISearchEngine` 详细设计

### 4.1 二级抽象：调度壳与算法策略解耦（策略模式）

`AIActor` 与 `ISearchEngine` 之间采用**策略模式（Strategy Pattern）**：`AIActor` 作为上下文调度壳，`ISearchEngine` 作为可热插拔的算法策略接口。

这种拆分同时服务于两个核心目标：
1. **多算法 Benchmark 对弈**：同一套 `AIActor` 可以自由装配多种不同的搜索算法策略（如随机基线、启发式评估、Alpha-Beta 剪枝、VCF/VCT 算杀、MCTS 等），在 Benchmark 中直接进行多算法两两对弈与性能横评，无需为每种算法重复编写并发与取消壳代码。
2. **跨语言后端解耦**：不改动 `GameController` 和 `AIActor`，即可在纯 C# 基线实现与原生 C11 动态库引擎之间自由切换。

- **`AIActor`（通用调度壳，托管层实现一次）**：负责将公用 `BoardSnapshot` 零拷贝裁剪为算法最小入参、线程池调度、并发防重入、取消信号桥接、异常规范化、可选进度转发、销毁守卫。
- **`ISearchEngine`（算法与语言策略插槽，按需多实现）**：纯同步极简决策契约，不依赖 `BoardSnapshot`（屏蔽 UI 用的 `MoveCount`、`LastMove` 等非核心字段），只接收“标准 15×15 盘面、当前执子方、规则、禁选点与取消令牌”，计算并返回落子坐标。

### 4.2 `ISearchEngine` 接口契约

```csharp
/// <summary>
/// AI 搜索进度载荷，可选推送至 EventSystem 第三层总线 (ai:search_progress)。
/// </summary>
public sealed record SearchProgress(
    int Depth,
    Coord BestMove,
    int Score,
    long NodesVisited);

/// <summary>
/// 语言无关的五子棋搜索算法插槽。
/// 实现可以是纯 C# 算法，也可以是封装了 C11 原生动态库的 P/Invoke 适配器。
/// </summary>
public interface ISearchEngine : IDisposable
{
    /// <summary>
    /// 同步计算下一步落子（由 AIActor 裁剪 BoardSnapshot 后投递至线程池调用，实现方无需自行开外层线程）。
    /// </summary>
    /// <param name="cells">标准 15×15 紧密行主序只读盘面（长度固定 225，索引为 row * 15 + col，取值 0 空 / 1 黑 / 2 白，严禁原地修改）。</param>
    /// <param name="currentPlayer">当前执子方（1 黑 / 2 白）。</param>
    /// <param name="rule">本局规则（Freestyle / Standard / Renju）。</param>
    /// <param name="lastMove">上一手逻辑坐标（空盘为 null），便于局部邻域启发式与开局库快速响应。</param>
    /// <param name="rejectedMoves">本回合禁选点，返回的坐标不得包含在其中。</param>
    /// <param name="timeBudgetMs">可选的本回合剩余时间预算（毫秒），不限时为 null。</param>
    /// <param name="onProgress">可选进度回调；为 null 时无需上报。</param>
    /// <param name="ct">协作取消令牌；触发时应尽快中止搜索并抛出 OperationCanceledException。</param>
    Coord Search(
        ReadOnlySpan<byte> cells,
        int currentPlayer,
        RuleKind rule,
        Coord? lastMove,
        IReadOnlyList<Coord> rejectedMoves,
        int? timeBudgetMs = null,
        Action<SearchProgress>? onProgress = null,
        CancellationToken ct = default);
}
```

> **为什么 `ISearchEngine.Search` 设计为同步方法？**
> 棋类搜索（Alpha-Beta、VCF/VCT、MCTS）本质上是 CPU 密集型计算（无论是纯 C# 还是原生 C11 调用）。将其定义为同步方法，由 `AIActor` 统一用 `Task.Run` 调度到线程池，可避免每个引擎实现重复编写异步包装与线程切换代码。

### 4.3 `AIActor` 内部状态与防重入设计

#### 为什么会出现并发重入？
正常轮流下棋不会重叠，但存在以下合法的异步取消竞态：
1. `AIActor` 正在后台线程深度搜索；
2. 玩家点击重开/悔棋，或触发单步超时，`GameController` 发出 `ct.Cancel()`；
3. 若底层引擎在宽限期（`LoopExitGraceMs`）内未能立即退出，控制器会放弃等待旧任务并开启新回合；
4. 新回合复用了同一个 `AIActor` 实例并发起新的 `RequestMoveAsync`——此时旧搜索线程可能尚未从底层引擎返回。

若直接并发进入同一个引擎上下文（如共享置换表或原生工作区），会导致数据竞争甚至原生内存损坏。

#### 内部字段与防护机制

| 字段 | 类型 | 说明 |
| :--- | :--- | :--- |
| `Name` | `string` | AI 名称（如 `"CSharp-Greedy"`、`"C-AlphaBeta-D6"`） |
| `Type` | `ActorType` | 恒返回 `ActorType.Ai` |
| `_engine` | `ISearchEngine` | 注入的底层算法实现 |
| `_searchGate` | `SemaphoreSlim(1, 1)` | **单槽异步门闩**，确保同一时刻最多只有一个搜索进入 `_engine` |
| `_onProgress` | `Action<SearchProgress>?` | 可选注入的搜索进度回调（宿主可按需桥接至第三层事件总线 `ai:search_progress`），避免 `AIActor` 直接耦合事件总线 |
| `_ownsEngine` | `bool` | 标记 `AIActor.Dispose()` 时是否级联释放 `_engine`（默认 `true`） |
| `_disposed` | `int` | 原子销毁标记（`0` 活跃 / `1` 已销毁） |

### 4.4 `AIActor.RequestMoveAsync` 执行流程

1. **前置检查**：
   - 若 `Volatile.Read(ref _disposed) != 0`，立即抛出 `ObjectDisposedException`。
   - 调用 `ct.ThrowIfCancellationRequested()`。
2. **获取单槽门闩（防重入）**：
   - 执行 `await _searchGate.WaitAsync(ct).ConfigureAwait(false)`。
   - **效果**：若上一次被取消的旧搜索尚未完全退出，新请求会在此处安全等待，**且受新回合的 `ct` 约束**——即便旧搜索因引擎 Bug 彻底卡死，新请求也能被新 `ct` 正常取消而不会死锁。
   - 获取门闩后二次检查 `_disposed`（若在等待门闩期间被销毁，释放门闩并抛 `ObjectDisposedException`）。
3. **线程池执行搜索**：
   - 构造可选进度回调 `progressCallback`：仅当 `_onProgress != null` 时启用，内部对 `_onProgress(progress)` 做异常隔离（吞掉订阅者异常，绝不中断搜索）。
   - 在 `try` 块中通过 `await Task.Run(() => _engine.Search(snapshot.Cells.Span, snapshot.CurrentPlayer, snapshot.Rule, snapshot.LastMove, rejectedMoves, timeBudgetMs, onProgress, ct), CancellationToken.None).ConfigureAwait(false)` 零拷贝裁剪并投递到线程池执行（`snapshot.Cells.Span` 在委托内部获取以避免捕获 `ref struct`；`Task.Run` 自身传 `CancellationToken.None`，确保只要进入 `try` 就由内部 `ct` 统一控制取消并走 `finally` 释放门闩）。
4. **结果与取消复核**：
   - 搜索返回后先调用 `ct.ThrowIfCancellationRequested()`（兜底处理某些原生引擎在检测到取消后仅返回无效坐标而非抛异常的情况）。
   - 返回 `Coord`。
5. **异常与释放**：
   - `finally` 中释放 `_searchGate.Release()`。
   - `OperationCanceledException`（当 `ct.IsCancellationRequested`）原样透传；其他异常原样向上抛出，由 `GameController` 按 `reason: 'error'` 终局。

### 4.5 `AIActor.Dispose()` 销毁契约

- 使用 `Interlocked.Exchange(ref _disposed, 1) == 1` 保证幂等。
- **不得在原生搜索仍运行时直接释放 `_engine`**（否则正在后台跑的原生线程会触发悬空指针崩溃 / Use-After-Free）。
- 销毁流程：
  1. 置位 `_disposed = 1`（拦截一切新请求）。
  2. 若 `_ownsEngine == true`：通过同步或异步路径在获取 `_searchGate`（等待可能残余的后台搜索退出）之后再调用 `_engine.Dispose()`。提供 `IAsyncDisposable.DisposeAsync()` 供异步调用方无阻塞等待释放；同步 `Dispose()` 在非 UI 线程等待门闩后释放（不调用 `_searchGate.Dispose()`，避免排队线程抛未预期异常）。

### 4.6 原生后端（C11 P/Invoke）接入 `ISearchEngine` 的通用约束

使用 C11 原生动态库实现 `ISearchEngine`（`NativeSearchEngine`）时，适配层与原生 C 引擎必须满足以下 5 条硬性约束（具体 C 头文件函数签名与结构体布局将在 `ai-algorithms.md` 中最终锁定）：

1. **快照只读拷贝**：托管侧通过 `fixed (byte* ptr = cells)` 直接固定 `ReadOnlySpan<byte>`（标准 `15×15` 紧密数组，长度 `225`，取值 `0/1/2`）并以 `const uint8_t*` 传入，C 引擎入口必须先转换并拷贝到引擎私有工作缓冲区（如更宽哨兵数组或 4 方向位棋盘）再做 make/unmake，严禁原地修改传入缓冲区。
2. **协作取消桥接**：托管适配层分配一个固定内存地址的 32 位整型取消标志（如 `int cancelFlag = 0`，固定指针传入 C 侧 `const volatile int32_t*` 或基于 C11 `<stdatomic.h>` 读取），通过 `ct.Register(() => Volatile.Write(ref cancelFlag, 1))` 在取消时置位；C 搜索在节点循环中周期性（如每 1024/4096 节点）轮询该标志并尽快返回。
3. **多实例可重入（无全局可变状态）**：C 引擎采用显式不透明上下文句柄模式（`gomoku_engine_t* create(...)` / `int search(gomoku_engine_t* ctx, ...)` / `void destroy(gomoku_engine_t* ctx)`），句柄由 C# `EngineSafeHandle`（继承 `SafeHandle`）托管封装，禁止使用进程级全局静态可变变量，确保控制台并行 Benchmark 多局同时运行互不干扰。
4. **严格错误码与内存安全**：C 层严禁调用 `abort()` / `exit()` 或产生未定义行为（空指针解引用、越界读写）；所有参数错误、内存分配失败与搜索中止状态均通过整型错误码（`int32_t`）返回给托管适配层，由适配层转换为托管异常或 `OperationCanceledException` 向上抛出。
5. **显式符号导出与固定宽度类型**：C ABI 头文件统一使用 `<stdint.h>` 固定宽度类型（`uint8_t`、`int32_t`、`int64_t`，禁用依赖平台的 `long`）与 `GOMOKU_API` 显式导出宏，避免 Windows（LLP64）与 Android ARM64（LP64）间的 ABI 差异。

---

## 5. `RemoteActor`（MVP 占位与边界预留）

MVP 阶段**不实现**联机对战，本节仅锁定架构边界，确保未来接入网络对手时无需改动 `GameController`：

1. **驱动形态**：与 `HumanActor` 一致，内部通过 `TaskCompletionSource<Coord>(TaskCreationOptions.RunContinuationsAsynchronously)` 将网络层的异步收包（WebSocket / SignalR / TCP）适配为 `RequestMoveAsync`。
2. **远端预校验责任**：在 [game-controller.md](./game-controller.md) 中，非 `Human` 类型触发非法落子受 `MaxAiInvalidRetries`（默认 `0`）限制。由于联机对端操作者通常是人类，远端客户端必须在发送网络包前于本地完成空位与边界预校验，避免误点直接被本端判负。
3. **网络异常语义**：当连接断开或网络层自身心跳/请求超时时，`RemoteActor` 必须以**非 `ct` 触发的异常**结束 `Task`（不可用传入的 `ct` 伪造 `OperationCanceledException`），使 `GameController` 明确按 `reason: 'error'` 终局而非静默退出。

---

## 6. 跨层契约核对表

对照 [game-controller.md](./game-controller.md) 第 8 节移交的全部 6 条契约约束，本层落实情况如下：

| 序号 | `GameController` 移交约束 | 本层落地点 |
| :---: | :--- | :--- |
| 1 | `IActor.RequestMoveAsync(snapshot, rejectedMoves, timeBudgetMs, ct)` 返回 `Coord` 且不重复返回 `rejectedMoves` | 第 2.1、2.2 节（`IActor` 签名与不变量 3）、第 4.2 节（透传给 `ISearchEngine`） |
| 2 | 单次调用无状态，兼容悔棋/重开后的快照回退 | 第 2.2 节（不变量 1：以当次 `snapshot` 为唯一真相） |
| 3 | 快照只读，原生引擎严禁原地 make/unmake | 第 2.2 节（不变量 2）、第 4.6 节（约束 1：先拷贝至私有工作区） |
| 4 | 协作取消，原生引擎周期性轮询取消标志尽快返回 | 第 2.2 节（不变量 4）、第 4.4、4.6 节（约束 2 + `ct` 复核） |
| 5 | `HumanActor` 内部 `TCS` 启用 `RunContinuationsAsynchronously` | 第 3.3、3.4、3.5 节 |
| 6 | 引擎可重入，支持同进程多局并行 Benchmark | 第 4.3 节（实例级 `_searchGate`）、第 4.6 节（约束 3：显式上下文句柄，无全局可变状态） |
