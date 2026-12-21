# 联机架构与服务端详细设计（本地单机 + 中心服务器权威联机）

## 1. 设计目标与架构决策定案

### 1.1 游玩模式定位（双模架构）

本项目采用商业离线/联机棋牌的主流双模架构，在不引入账号系统和数据库的前提下，同时满足**断网可玩**与**随时联机**：

| 游玩模式 | 网络要求 | 权威 `GameController` 位置 | 典型场景 |
| :--- | :---: | :--- | :--- |
| **本地单机（人机 AI / 双人同屏）** | **断网可玩** | 本机 App 内 | 离线与本地 AI 对弈、面对面无网时使用一台设备轮流落子（`Human vs Human`） |
| **联机对战（面对面 4 位码 / 远程 6 位码）** | 有网即可（Wi-Fi / 4G / 5G） | **中心服务器（`Gomoku.Server`）** | 面对面输入相同 4 位数字快速开局、远程分享 6 位房间号好友约战 |

### 1.2 核心架构决策

1. **一份 `Gomoku.Core`，双端复用**：
   - 客户端继续保留 `Gomoku.Core` 以支持断网单机与本地 AI。
   - 中心服务器（ASP.NET Core）直接引用同一个 `Gomoku.Core` 类库，为每个联机房间实例化独立的 `GameController` 作为**唯一权威裁判（Server-Authoritative）**。
2. **为何采用“服务端权威 `GameController`”而非对等 `RemoteActor`**：
   - **消除状态脑裂**：避免弱网环境下两端各自计时导致“一方判超时、另一方已落子”的状态分歧；胜负、禁手、超时、并发认输全部由服务端单一事实来源裁决。
   - **原生契合既有事件恢复协议**：[event-system.md](./event-system.md) 第 2.1 节已定义的 `seq` 单调序号 + `sessionId` + `GetStateSnapshot()` 断线重连恢复协议，天然适用于“服务端推送只读事件流、客户端纯视图消费”。
3. **MVP 联机阶段明确不做的事项（控制复杂度）**：
   - **不引入账号体系与数据库**：采用纯内存房间 + 客户端本地临时身份凭证（`clientId`），降低运维与开发复杂度。
   - **不做纯断网局域网两机直连**：避免投入高昂成本处理 Android UDP 广播权限（`MulticastLock`）、Wi-Fi AP 隔离与手机内嵌服务端保活问题；面对面联机统一通过中心服务器 + 4 位房间号实现（与微信面对面建群体验一致）。
   - **默认不支持联机悔棋与观战**：架构层面预留扩展点，联机 MVP 聚焦稳定流畅的 1v1 对弈闭环。

### 1.3 系统拓扑与 Monorepo 增量

在 [engineering-and-release.md](./engineering-and-release.md) 既有的 Monorepo 结构中，仅新增 **`Gomoku.Protocol`** 与 **`Gomoku.Server`** 两个项目，`Gomoku.Core` 保持零外部依赖且核心逻辑无需重构：

```text
+-------------------------------------------------------------------+
|                   UI / View 层 (Gomoku.Maui)                      |
|      ViewState + 5层画布 + 触控输入 (统一面向 IGameSession)         |
+---------------------------------+---------------------------------+
                                  |
                         IGameSession (统一会话抽象)
                   /                               \
                  v                                 v
   +-----------------------------+     +-----------------------------------+
   |      LocalGameSession       |     |         OnlineGameSession         |
   |  (本地单机: 包装 Controller) |     |   (联机客户端: SignalR Client)     |
   +--------------+--------------+     +-----------------+-----------------+
                  |                                      | WebSocket (wss://)
                  v                                      v
     [App 内本地 GameController]        +-----------------------------------+
     (HumanActor + AIActor/Human)       |     Gomoku.Server (ASP.NET Core)  |
                                        |  GomokuHub + RoomManager (纯内存)  |
                                        |  每个 GameRoom 独占:               |
                                        |    GameController                 |
                                        |    + Black HumanActor             |
                                        |    + White HumanActor             |
                                        +-----------------------------------+
```

**新增项目依赖矩阵**：

| 项目 | 目标框架（TFM） | 允许引用 | 职责 |
| :--- | :--- | :--- | :--- |
| `Gomoku.Protocol` | `net9.0`（与 `Gomoku.Core` 一致） | `Gomoku.Core`（仅复用 `Coord`、`RuleKind` 等基础值类型） | 联机 DTO、SignalR 强类型接口（`IGomokuHub` / `IGomokuClient`）、`IGameSession` 抽象 |
| `Gomoku.Server` | `net9.0`（ASP.NET Core） | `Gomoku.Core`、`Gomoku.Protocol` | 内存房间管理、断线宽限管理、SignalR 网关、空闲房间回收服务 |
| `Gomoku.Maui` | `net9.0-android`; `net9.0-windows...` | 原有依赖 + `Gomoku.Protocol` | 新增 `LocalGameSession`、`OnlineGameSession` 及联机进房页面 |

---

## 2. 客户端统一会话抽象（`IGameSession`）

为避免 UI 层分别针对“本地 `GameController`”和“远端 SignalR”写两套视图逻辑，在 UI（`ViewState`）与底层对局驱动之间引入极薄的 **`IGameSession`** 抽象层。

### 2.1 接口契约（C#）

```csharp
/// <summary>
/// 当前客户端在本次会话中所扮演的执子角色。
/// </summary>
public enum SeatRole
{
    None = 0,
    Black = 1,
    White = 2,
    Both = 3   // 本地双人同屏模式，黑白双方均由本机输入
}

/// <summary>
/// 客户端对局会话的统一抽象，屏蔽本地对局与远端联机差异。
/// </summary>
public interface IGameSession : IAsyncDisposable
{
    bool IsOnline { get; }
    SeatRole LocalRole { get; }

    /// <summary>订阅核心对局事件流（与 event-system.md 2.1 节恢复协议一致）。</summary>
    IDisposable Subscribe(Action<GameEventDto> handler);

    /// <summary>订阅联机房间状态变更（本地模式可为空实现）。</summary>
    IDisposable SubscribeRoomState(Action<RoomStateDto> handler);

    /// <summary>获取完整状态快照，用于初始化视图或断线重连恢复。</summary>
    Task<SessionSnapshotDto> GetStateSnapshotAsync(CancellationToken ct = default);

    /// <summary>提交人类落子坐标。</summary>
    Task<bool> SubmitMoveAsync(Coord coord, CancellationToken ct = default);

    /// <summary>发起认输（本地单人/人机或联机模式均自动作用于己方座位）。</summary>
    Task<bool> ResignAsync(CancellationToken ct = default);

    /// <summary>发起悔棋（联机 MVP 默认返回 false）。</summary>
    Task<bool> UndoAsync(CancellationToken ct = default);

    /// <summary>本地模式等价于重开本局；联机模式表示举手请求“再来一局”。</summary>
    Task<bool> RequestRematchAsync(CancellationToken ct = default);
}
```

### 2.2 两种实现类对比

| 维度 | `LocalGameSession`（单机） | `OnlineGameSession`（联机） |
| :--- | :--- | :--- |
| **底层驱动** | 本地 `GameController` + `HumanActor`（+ `AIActor`） | `Microsoft.AspNetCore.SignalR.Client.HubConnection` |
| **事件来源** | 订阅本地 `GameController.Subscribe`，转换为 `GameEventDto` 透传 | 监听 SignalR `OnGameEvent`，转发给订阅者 |
| **快照恢复** | 同步调用本地 `GameController.GetStateSnapshot()` 包装返回 | 异步调用服务端 `GetStateSnapshotAsync(roomCode)` |
| **落子路由** | 按当前执子方路由至对应 `HumanActor.TrySubmitMove(coord)` | 本地先按 `ViewState` 预检“轮到己方且目标为空位”，再调用 `hub.SubmitMoveAsync` |
| **断线重连** | 不适用 | 启用 `WithAutomaticReconnect()`；重连成功后自动重新调用 `JoinOrCreateRoomAsync` 并按 `seq` 协议拉取快照对齐视图 |

### 2.3 `UI.md` 对接微调规范

承接 [UI.md](./UI.md) 第 4、5 节，UI 层面向 `IGameSession` 仅需增加以下轻度适配：

1. **落子输入门控**：仅当 `ViewState.ControllerState == Playing` 且当前执子方匹配 `session.LocalRole`（`Both` 或与 `CurrentPlayer` 一致）时，才允许触发落子预览与 `SubmitMoveAsync`。
2. **控制栏联机状态矩阵**（补充 [UI.md](./UI.md) 第 5.2 节）：
   - **开始/新对局**：联机对局中隐藏；改为“离开房间”。
   - **重开 / 再来一局**：联机中仅在 `Finished` 状态可用，点击后变为“等待对手同意再来一局”。
   - **悔棋**：联机模式禁用/隐藏。
   - **认输**：联机 `Playing` 状态下己方随时可用（无论当前是否轮到自己），固定认输己方座位。
3. **对手在线状态与倒计时**：
   - 依据 `RoomStateDto` 展示对手昵称、执子色与在线/断线宽限倒计时提示。
   - 依据 `turn_started` 与 `SessionSnapshotDto` 携带的 `RemainingTurnMs` 做纯本地展示倒计时，最终超时裁决唯一以服务端下发的 `game_ended(reason: timeout)` 为准。

---

## 3. 中心服务端详细设计（`Gomoku.Server`）

### 3.1 核心复用技巧：服务端直接复用 `HumanActor`

服务端每个 `GameRoom` 内部持有一个 `GameController` 和两个 **`HumanActor`** 实例（`_blackActor`、`_whiteActor`），**无需编写新的 `IActor` 实现类，也不使用 `ActorType.Remote`**：

- **落子驱动**：收到某客户端的 `SubmitMoveAsync(roomCode, sessionId, row, col)` 后，校验该连接对应的座位（黑/白）及 `sessionId == _controller.SessionId`，直接调用对应座位的 `_actor.TrySubmitMove(new Coord(row, col))`。
- **天然满足并发与容错语义**：
  1. 非己方回合、重放旧包或快速连点时，`HumanActor.TrySubmitMove` 内部通过原子操作自动丢弃并返回 `false`（见 [actor.md](./actor.md) 第 3.4 节）。
  2. 若客户端因状态短暂滞后提交了已被占用的坐标，`GameController` 将其按 `ActorType.Human` 处理——派发 `invalid_move` 而不直接触发 `MaxAiInvalidRetries` 判负（规避了 [game-controller.md](./game-controller.md) 第 5.2 节对非人类 Actor 非法即判负的限制）。
  3. 服务端在 `GameRoom` 内订阅 `_controller.Subscribe(...)`，将控制器产出的每一个 `GameEvent` 实时序列化并广播至该房间的 SignalR Group。

### 3.2 无账号临时身份凭证（`ClientId`）

- 客户端首次启动生成不可变 `Guid` 字符串（`clientId`）持久化在本地存储（MAUI `Preferences`），另提供用户可编辑的显示昵称（`nickname`，默认如 `"棋手_xxxx"`）。
- `clientId` **仅用于单局内的座位绑定与断线重连认领**，不构成安全账号体系，不落数据库。

### 3.3 `RoomManager` 与内存防泄漏回收

- **存储结构**：`ConcurrentDictionary<string, GameRoom> _rooms`（Key 为标准化后的房间号字符串）与 `ConcurrentDictionary<string, ConnectionBinding> _connections`（反查 `ConnectionId -> (RoomCode, ClientId)`，供 `OnDisconnectedAsync` 快速定位）。
- **房间号规范**：
  - 房间号统一为 **4~6 位纯数字字符串**（服务端校验 `^[0-9]{4,6}$`）。
  - **面对面联机**：双方在 UI 输入相同的 **4 位数字**，直接调用同一入口 `JoinOrCreateRoomAsync`。
  - **远程好友联机**：一方点击“创建远程房间”，客户端随机生成 **6 位数字**调用 `JoinOrCreateRoomAsync`，将 6 位码分享给好友，好友输入同一号码进入。
- **后台空闲回收服务（`RoomCleanupService : BackgroundService`）**：每 60 秒扫描一次 `_rooms`，满足以下任一条件则从字典移除并调用 `await room.DisposeAsync()` 释放 `GameController` 与定时器：
  1. `Waiting` 状态超过 **5 分钟**仍未凑齐两人；
  2. 房间内双方均离线超过 **2 分钟**；
  3. `Finished` 状态超过 **10 分钟**未开启新一局。

### 3.4 `GameRoom` 状态机与并发安全

每个 `GameRoom` 内部使用独立异步锁 `SemaphoreSlim(1, 1) _roomLock` 串行化进房、退房、断线、重连与再来一局操作（与 `GameController._opLock` 相互独立，且**严禁在 `GameController` 事件回调中同步获取 `_roomLock`**，防止死锁）。

```text
               玩家1进房                      玩家2进房 (自动 StartNewGameAsync)
  [不存在] -----------------> [Waiting] -----------------------------------------> [Playing]
                                 │                                                   │   ^
                                 │ 房主离开 / 等待超时                                 │   │ 双方点“再来一局”
                                 v                                    终局(胜/平/认输/超时) │ (交换黑白 StartNewGame)
                             [Disposed] <--------------- 双方离开 / 空闲超时 -------- [Finished]
```

**核心房间规则**：

1. **统一进房逻辑（`JoinOrCreateRoomAsync`）**：
   - 房间不存在 → 创建 `GameRoom`，该 `clientId` 落座 **黑方（Seat 1）**，房间处于 `Waiting`。
   - 房间存在且 `clientId` 匹配黑方或白方 → **断线重连/顶号**：取消该座位的断线宽限定时器，更新 `ConnectionId` 与 `IsOnline = true`，将新连接加入 SignalR Group，返回当前座位与完整 `SessionSnapshotDto`。
   - 房间存在且处于 `Waiting`（仅有黑方）→ 该 `clientId` 落座 **白方（Seat 2）**，房间进入 `Playing`，调用 `_controller.StartNewGameAsync(_blackActor, _whiteActor, matchConfig)` 自动开局。
   - 房间已满（黑白座位均已被其他 `clientId` 占用）→ 返回 `JoinStatus.RoomFull`。
2. **断线宽限期（Grace Period，默认 60 秒）**：
   - `OnDisconnectedAsync` 触发时，通过 `_connections` 找到对应 `GameRoom` 与座位（仅当断连的 `ConnectionId` 仍等于该座位当前 `ConnectionId` 时生效，防止旧连接延迟断连误伤已重连的新连接）。
   - 若处于 `Waiting` 且黑方离开，直接标记离线并按短超时回收；若处于 `Playing`，**不立即终止 `GameController`**，标记该座位 `IsOnline = false`、记录 `OfflineDeadlineUtc`、广播 `OnRoomStateChanged`，并启动 60 秒宽限任务。
   - 宽限期满仍未重连且对局仍为 `Playing` → 服务端代调用 `_controller.ResignAsync(offlineSeat)` 判对方获胜，正常走完 `game_ended` 与 `game_shutdown` 流程。
3. **主动离开（`LeaveRoomAsync`）**：
   - 若对局处于 `Playing`，主动离开视为直接认输（调用 `_controller.ResignAsync(seat)`），不进入断线宽限期。
   - 若对局处于 `Waiting` 或 `Finished`，清除该座位连接绑定并广播 `OnRoomStateChanged` 通知对方。
4. **再来一局（`RequestRematchAsync`）**：
   - 仅在 `Finished` 且双方均在线时有效。
   - 房间维护 `HashSet<int> _rematchReadySeats`；单方点击后广播 `OnRoomStateChanged`（含 `RematchReadySeats`）提示对手；双方均就绪后清空集合，**自动交换黑白座位（原白执黑、原黑执白）**并调用 `_controller.StartNewGameAsync(...)` 开启新局（`SessionId` 递增，双方收到新的 `OnRoomStateChanged` 与 `game_started`）。

---

## 4. 通信协议与 SignalR 契约（`Gomoku.Protocol`）

### 4.1 强类型 Hub 契约

服务端 Hub 路由约定为 `/hubs/gomoku`，客户端与服务端共享以下强类型接口：

```csharp
/// <summary>客户端 -> 服务端调用契约</summary>
public interface IGomokuHub
{
    Task<JoinRoomResultDto> JoinOrCreateRoomAsync(
        string roomCode,
        string clientId,
        string nickname,
        RuleKind rule = RuleKind.Freestyle,
        int? moveTimeoutMs = 60_000);

    Task<SessionSnapshotDto?> GetStateSnapshotAsync(string roomCode);
    Task<bool> SubmitMoveAsync(string roomCode, long sessionId, int row, int col);
    Task<bool> ResignAsync(string roomCode, long sessionId);
    Task RequestRematchAsync(string roomCode, long sessionId);
    Task LeaveRoomAsync(string roomCode);
}

/// <summary>服务端 -> 客户端推送契约</summary>
public interface IGomokuClient
{
    Task OnRoomStateChanged(RoomStateDto roomState);
    Task OnGameEvent(GameEventDto gameEvent);
    Task OnError(string code, string message);
}
```

### 4.2 核心 DTO 与多态序列化规范

为避免将 `Gomoku.Core` 内部类型（如 `ReadOnlyMemory<byte>`、`ImmutableArray<Coord>`、单机 `Environment.TickCount64`）直接暴露到网络层，`Gomoku.Protocol` 定义面向 JSON 序列化的轻量 DTO：

1. **房间与座位 DTO**：
   - `JoinRoomResultDto(bool Success, string? ErrorCode, string? ErrorMessage, SeatRole AssignedSeat, RoomStateDto? RoomState, SessionSnapshotDto? Snapshot)`
   - `PlayerSeatDto(int Seat, string Nickname, bool IsOnline, long? OfflineGraceRemainingMs)`
   - `RoomStateDto(string RoomCode, RoomPhase Phase, RuleKind Rule, int? MoveTimeoutMs, PlayerSeatDto? Black, PlayerSeatDto? White, int[] RematchReadySeats)`
2. **状态快照 DTO（`SessionSnapshotDto`）**：
   - 对应 [game-controller.md](./game-controller.md) 第 3.3 节的 `ControllerStateSnapshot`，补充联机倒计时字段：
     - `Seq` (`long`)、`SessionId` (`long`)、`State` (`ControllerState`)
     - `Rule` (`RuleKind`)、`OpeningMoves` (`CoordDto[]`)、`MoveTimeoutMs` (`int?`)
     - `RemainingTurnMs` (`int?`)：当前回合剩余时间（毫秒），由服务端用 `MoveTimeoutMs - (UtcNow - turnStartedUtc)` 计算，**不依赖客户端本地时钟**
     - `Cells` (`byte[]`，长度固定 `225`，标准 `15×15` 行主序，`0` 空 / `1` 黑 / `2` 白)
     - `CurrentPlayer` (`int`)、`MoveCount` (`int`)、`LastMove` (`CoordDto?`)
     - `End` (`GameEndInfoDto?`)
3. **事件流多态 DTO（`GameEventDto`）**：
   - 与 [event-system.md](./event-system.md) 第 2.2 节全部 7 类核心事件一一对应，统一携带 `Seq`、`SessionId`：
     - `GameStartedEventDto`、`TurnStartedEventDto`（额外携带 `int? RemainingTurnMs`）、`MoveAppliedEventDto`、`InvalidMoveEventDto`、`UndoPerformedEventDto`、`GameEndedEventDto`、`GameAbortedEventDto`。
   - 使用 `System.Text.Json` 原生多态标注，零手写解析器：
     ```csharp
     [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
     [JsonDerivedType(typeof(GameStartedEventDto), "game_started")]
     [JsonDerivedType(typeof(TurnStartedEventDto), "turn_started")]
     [JsonDerivedType(typeof(MoveAppliedEventDto), "move_applied")]
     [JsonDerivedType(typeof(InvalidMoveEventDto), "invalid_move")]
     [JsonDerivedType(typeof(UndoPerformedEventDto), "undo_performed")]
     [JsonDerivedType(typeof(GameEndedEventDto), "game_ended")]
     [JsonDerivedType(typeof(GameAbortedEventDto), "game_aborted")]
     public abstract record GameEventDto(long Seq, long SessionId);
     ```

### 4.3 客户端事件去重与重连恢复协议

严格遵循 [event-system.md](./event-system.md) 第 2.1 节与 [UI.md](./UI.md) 第 4.2 节的既有恢复协议，确保“进房瞬间”或“断线重连瞬间”不漏子、不乱序：

1. 客户端先注册 SignalR `OnGameEvent` 监听并暂存事件至本地队列；
2. 调用 `JoinOrCreateRoomAsync`（或重连后调用 `GetStateSnapshotAsync`）拿到包含 `Seq` 的 `SessionSnapshotDto`，以此全量重建视图并记录 `baseSeq = snapshot.Seq`、`activeSessionId = snapshot.SessionId`；
3. 回放队列并处理后续推送：丢弃 `ev.Seq <= baseSeq` 的历史事件；仅当收到 `game_started` 且 `ev.SessionId > activeSessionId` 时推进局号并重建棋盘；其余事件按 `ev.SessionId == activeSessionId` 过滤并幂等应用。

---

## 5. 关键交互时序

### 5.1 进房开局、对弈与断线重连

```text
玩家 A (黑)                   Gomoku.Server (GameRoom + Controller)               玩家 B (白)
  │                                          │                                         │
  ├─ JoinOrCreate("8848", idA) ─────────────►│ 创建房间, A 坐黑方 (Waiting)              │
  │◄─ JoinResult(Seat=Black, Waiting) ───────┤                                         │
  │                                          │◄────────── JoinOrCreate("8848", idB) ───┤
  │                                          │ B 坐白方, 调 StartNewGameAsync()         │
  │◄─ OnRoomStateChanged(Playing) ───────────┼── OnRoomStateChanged(Playing) ─────────►│
  │◄─ OnGameEvent(game_started, seq=1) ──────┼── OnGameEvent(game_started, seq=1) ────►│
  │◄─ OnGameEvent(turn_started, Black) ──────┼── OnGameEvent(turn_started, Black) ────►│
  │                                          │                                         │
  ├─ SubmitMove(sid=1, 7, 7) ───────────────►│ _blackActor.TrySubmitMove(7, 7)         │
  │                                          │ Board.PlaceMove -> Continue             │
  │◄─ OnGameEvent(move_applied, 7,7) ────────┼── OnGameEvent(move_applied, 7,7) ──────►│
  │◄─ OnGameEvent(turn_started, White) ──────┼── OnGameEvent(turn_started, White) ────►│
  │                                          │                                         │
  │       [玩家 B 切后台断线]                 │                                         │
  │◄─ OnRoomStateChanged(B: Offline, 60s) ───┤ 保留对局, 启动 60s 宽限计时               │
  │                                          │◄── 自动重连 + JoinOrCreate("8848",idB) ──┤
  │                                          │ 取消宽限, 更新 ConnectionId              │
  │                                          ├── JoinResult(最新 SessionSnapshotDto) ─►│
  │◄─ OnRoomStateChanged(B: Online) ─────────┼── OnRoomStateChanged(B: Online) ───────►│
```

### 5.2 终局与交换先后手再来一局

```text
玩家 A (黑)                   Gomoku.Server (GameRoom + Controller)               玩家 B (白)
  │                                          │                                         │
  │◄─ OnGameEvent(game_ended, BlackWin) ─────┼── OnGameEvent(game_ended, BlackWin) ───►│
  │                                          │ 房间切为 Finished                        │
  ├─ RequestRematch(sid=1) ─────────────────►│ 记录 Black 已就绪                        │
  │◄─ OnRoomStateChanged(Ready=[1]) ─────────┼── OnRoomStateChanged(Ready=[1]) ───────►│
  │                                          │◄────────────── RequestRematch(sid=1) ───┤
  │                                          │ 双方就绪: 交换黑白座位 (B执黑, A执白)      │
  │                                          │ 调 StartNewGameAsync(sid=2)              │
  │◄─ OnRoomStateChanged(A=White, B=Black) ──┼── OnRoomStateChanged(A=White, B=Black) ►│
  │◄─ OnGameEvent(game_started, sid=2) ──────┼── OnGameEvent(game_started, sid=2) ────►│
```

---

## 6. 部署与未来演进边界

### 6.1 轻量部署规格

- **硬件需求**：纯内存五子棋单桌内存占用极小（KB 级），最低配 **1 核 2G** Linux 云服务器即可稳定承载上千桌并发。
- **HTTPS / WSS 接入**：Android 9+ 默认禁止明文 HTTP/WS 流量。推荐使用 **Docker + Caddy** 反向代理 `Gomoku.Server`（Caddy 自动签发并续期 Let's Encrypt 证书，原生支持 WebSocket 升级），客户端统一连接 `https://<domain>/hubs/gomoku`。
- **单实例约束**：纯内存房间默认部署为单实例进程；MVP 阶段无需引入 Redis Backplane。

### 6.2 未来演进路径（零破坏性扩展）

| 未来需求 | 演进方式 | 对 `Gomoku.Core` 的影响 |
| :--- | :--- | :---: |
| **账号系统 / 登录鉴权** | 在 `GomokuHub` 启用 JWT 鉴权，将座位绑定的 `clientId` 替换为 `Context.UserIdentifier` | 无影响 |
| **棋谱落盘 / 战绩 / Elo 排行榜** | 引入 PostgreSQL / SQLite，在服务端 `GameController` 上挂载 `on('game_shutdown')` 钩子将 `MatchSummary` 异步入库 | 无影响 |
| **随机在线匹配（大厅匹配）** | 在 `Gomoku.Server` 新增 `MatchmakingQueue`，撮合成功时自动生成房间号并把双方拉入同一个 `GameRoom` | 无影响 |
| **联机协商悔棋** | 在 `IGomokuHub` 增加 `RequestUndo` / `RespondUndo`，双方同意后由服务端调用 `_controller.UndoAsync()`（需放开联机悔棋策略或通过 `HumanActor` 现成能力直接回退） | 极小 |
| **彻底断网局域网两机联机（二期可选）** | 客户端新增 `LanGameSession` / 内嵌轻量 `LanHost` 实现同一 `IGameSession` 接口 | 无影响 |

---

## 7. 跨文档契约核对表

| 关联文档 | 契约衔接点 | 对齐状态 |
| :--- | :--- | :--- |
| [event-system.md](./event-system.md) | 复用 7 类核心事件语义、`seq` 全局递增序号、`sessionId` 局号推进与快照去重恢复协议 | 完全对齐 |
| [game-controller.md](./game-controller.md) | 服务端独占 `GameController` 裁决胜负与 `MoveTimeoutMs`；利用 `HumanActor` 避免网络重发误触发 `MaxAiInvalidRetries` 判负；停机/销毁统一走 `DisposeAsync()` | 完全对齐 |
| [actor.md](./actor.md) | 直接复用 `HumanActor`（`TCS` + `RunContinuationsAsynchronously`）承接网络落子，无需在客户端侧启用对等 `RemoteActor` | 完全对齐 |
| [UI.md](./UI.md) | 通过 `IGameSession` 承接原 `GameController` + `HumanActor` 对接逻辑，补充 `LocalRole` 门控与联机控制栏状态 | 完全对齐 |
| [engineering-and-release.md](./engineering-and-release.md) | 遵循 Monorepo 单向依赖与“MVP 不建数据库”原则，服务端作为独立项目 `src/Gomoku.Server` 增量接入 | 完全对齐 |
