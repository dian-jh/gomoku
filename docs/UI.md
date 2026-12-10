# UI 层架构与对接设计

## 1. 模块定位与依赖边界

UI 层是系统的**纯表现与交互外壳**（支持初期 Web UI 验证与目标平台 .NET MAUI Android），不包含任何五子棋规则判定、回合调度或 AI 逻辑。

```text
+-------------------------------------------------------------------+
|                     UI / View 层 (MAUI / Web)                     |
|    视图状态机 (ViewState) + 棋盘画布渲染 + 控制栏交互              |
+------------------+------------------------------+-----------------+
                   |                              |
   1. 订阅只读流    | 2. 发起控制指令              | 3. 推送人类点击
   (subscribe /    | (Start / Reset /             | TrySubmitMove(coord)
    events.on)     |  Undo / Resign)              |
                   v                              v
+--------------------------------------+  +-------------------------+
|       GameController 层 (裁判)        |  |       HumanActor        |
+--------------------------------------+  +-------------------------+
```

- **明确负责**：
  1. 维护轻量视图模型（`ViewState`），订阅 `GameController` 事件流并驱动画面重绘。
  2. 将屏幕触控/鼠标坐标换算为逻辑坐标 `(row, col)`，推送给当前 `HumanActor`。
  3. 将“开始、重开、悔棋、认输、切换模式”等按钮动作转发为 `GameController` 异步指令，并按当前状态管理按钮可用性。
- **明确不负责**：不直接修改 `Board`、不做五连/禁手判定、不自行计时判超时、不直接调用 `ISearchEngine`。

---

## 2. 棋盘几何比例、坐标映射与触控策略

同步并承接 [design.md](./design.md) 第 3 节规范，所有渲染与触控计算均在**设备无关坐标空间（DIP / CSS px）**内完成，不混用物理像素。

### 2.1 棋盘几何比例

采用 15×15 标准棋盘（15 条横线、15 条纵线，共 225 个交叉点）。以单格间距 $U$ 为基准单元，单边留白 $P$ 默认取 $1.0U$，画布在非正方形视图中居中时的左上角偏移记为 $(O_x, O_y)$：

| 视觉元素 | 比例（以 $U$ 为基准） | 说明 |
| :--- | :--- | :--- |
| 单格宽高 | `1.0` | 基准单元 $U$ |
| 纯网格总边长 | `14.0` | 15 条线构成 14 个间隔 |
| 单边留白 $P$ | `0.8 ~ 1.0` | 默认 `1.0` |
| 棋盘外盘总边长 | `15.6 ~ 16.0` | `14 + 2P`，据此由视口短边反推 $U = \frac{\min(W, H)}{14 + 2P}$ |
| 棋子直径 | `0.90 ~ 0.92` | 留出微小缝隙避免视觉粘连 |
| 星位直径 | `0.20 ~ 0.22` | 天元 `(7,7)` 与四星 `(3,3),(3,11),(11,3),(11,11)` |
| 网格线粗细 | `0.025 ~ 0.03` | — |

### 2.2 坐标双向换算

- **逻辑坐标 `(row, col)` → 画布中心点 `(px, py)`**：

$$
\text{px} = O_x + P + \text{col} \times U, \qquad \text{py} = O_y + P + \text{row} \times U
$$

- **触控/鼠标坐标 `(touchX, touchY)` → 逻辑坐标 `(row, col)`**：

$$
\text{col} = \text{round}\left(\frac{\text{touchX} - O_x - P}{U}\right), \qquad \text{row} = \text{round}\left(\frac{\text{touchY} - O_y - P}{U}\right)
$$

- **基础越界过滤**：换算结果必须满足 `0 <= row < 15` 且 `0 <= col < 15`，否则忽略本次点击。

### 2.3 触控防误触策略（定案）

针对 [design.md](./design.md) 3.2 节提出的移动端小屏触控问题（360dp 宽屏幕上 $U \approx 22\text{dp}$，$0.45U$ 半径过小），按交互形态区分两种可切换模式：

| 交互模式 | 适用场景 | 行为定义 |
| :--- | :--- | :--- |
| **直接落子模式**（默认：桌面/Web） | 鼠标或大屏平板 | 满足越界检查且欧氏距离平方 $(\text{touchX} - \text{px})^2 + (\text{touchY} - \text{py})^2 \le (0.45 U)^2$ 时，直接提交落子 |
| **预览确认模式**（推荐：手机小屏） | 移动端触控 | 棋盘有效区域内直接取最近交叉点（无点击盲区），先在视图层高亮**预览虚影**；再次点击同一交叉点或点击“确认落子”按钮后才调用 `TrySubmitMove` 提交，点击其他空位则移动虚影 |

> **职责归属**：预览虚影属于纯 UI 本地暂态，不经过 `GameController` 或 `HumanActor`；轮到 AI、悔棋、重开或终局时自动清除预览虚影。

---

## 3. 画布渲染图层顺序

按自底向上的顺序分 5 层绘制（视觉配色与具体框架控件待实现阶段自定）：

| 层级 | 图层名称 | 绘制内容 | 重绘频率 |
| :---: | :--- | :--- | :--- |
| 1 | **静态棋盘层** | 棋盘底板、15×15 网格线、5 个星位（可选行列坐标刻度） | 仅视口尺寸变化时重建 |
| 2 | **棋子层** | 遍历当前视图盘面绘制黑子、白子 | `game_started`、`move_applied`、`undo_performed` |
| 3 | **交互标记层** | 最后一手高亮标记、可选手数序号、移动端预览虚影 | 落子、悔棋或预览移动时 |
| 4 | **终局连线层** | `WinningLine` 非空时，按 `WinningLine[0]` → `WinningLine[^1]` 绘制胜利连线（`IRuleEngine` 已保证连线端点有序） | `game_ended` |
| 5 | **调试覆盖层**（可选） | 监听 `ai:search_progress` 绘制 AI 当前首选点与评估分 | 仅调试开关开启时 |

---

## 4. 与 `GameController` / `EventSystem` 的对接协议

### 4.1 线程切换与防死锁规范

1. **统一主线程切回**：事件回调线程不确定（`move_applied` 等在线程池触发，`game_started` / `undo_performed` 等在指令调用线程触发）。UI 订阅入口必须第一时间将事件投递回 UI 主线程（MAUI 使用 `MainThread.BeginInvokeOnMainThread`，Blazor 使用 `InvokeAsync`）再更新 `ViewState` 与触发重绘。
2. **禁止回调内同步重入**：严禁在 `subscribe` 或 `events.on` 回调中同步调用并 `await` 控制器写方法（`StartNewGameAsync` / `ResetAsync` / `UndoAsync` / `ResignAsync`），需要自动触发控制指令时必须通过 UI 调度器或 `Task.Run` 异步脱钩。

### 4.2 初始化与页面重建恢复协议

严格遵循 [event-system.md](./event-system.md) 2.1 节的恢复协议，防止订阅与首帧快照之间漏事件或乱序：

1. 调用 `controller.Subscribe(OnGameEvent)` 注册订阅，将到达的事件先暂存至队列。
2. 调用 `var snap = controller.GetStateSnapshot()`，记录 `activeSessionId = snap.SessionId` 与 `baseSeq = snap.Seq`，按 `snap.Board`、`snap.State`、`snap.Config`、`snap.End` 完整初始化视图。
3. 回放队列并处理后续实时事件：
   - 丢弃 `ev.Seq <= baseSeq` 的历史事件；
   - 收到 `game_started` 且 `ev.SessionId > activeSessionId` 时更新 `activeSessionId` 并全量重建棋盘；
   - 其余事件若 `ev.SessionId != activeSessionId` 则直接丢弃。

### 4.3 核心事件与自定义频道响应表

所有核心事件处理必须保持**幂等**：

| 事件 / 频道 | UI 视图响应 |
| :--- | :--- |
| `game_started` | 清空棋子、预览虚影与胜利连线；按 `openingMoves` 黑白交替落入开局棋子；更新双方名称/类型、规则标签与控制栏状态为 `Playing` |
| `turn_started` | 更新当前执子方指示器（`player`）；若 `actorType == Ai` 显示“AI 思考中”状态；若配置了 `MoveTimeoutMs` 则启动/重置 UI 侧纯展示倒计时（最终判负仍以控制器为准） |
| `move_applied` | 按 `(row, col, player)` 覆盖绘制棋子，更新最后一手高亮与步数显示；清除预览虚影 |
| `invalid_move` | 保持盘面不变，给出轻量反馈（如提示文字/轻微震动），按需展示 `reason` |
| `undo_performed` | 直接以事件携带的 `snapshot` 全量重绘棋盘与最后一手高亮；清除预览虚影 |
| `game_ended` | 停止思考提示与倒计时；若 `winningLine` 非空则绘制胜利连线；弹出或显示终局结果（`winner`、`reason`、`detail`）；切换控制栏状态为 `Finished` |
| `game_aborted` | 清除思考提示与倒计时；等待新局 `game_started` 或回到 `Idle` |
| `events: ui:toast`（自定义频道） | 展示外围钩子发出的轻量提示消息（如悔棋次数已达上限、首手限天元拦截提示） |
| `events: ai:search_progress`（可选） | 调试模式开启时更新调试覆盖层的深度、候选点与评分 |

---

## 5. 用户交互与控制栏对接

### 5.1 棋盘点击路由至 `HumanActor`

UI 在确认最终逻辑坐标 `coord` 后，按对局模式推送给对应的 `HumanActor`：

- **人机对弈（Human vs AI / AI vs Human）**：直接调用己方 `humanActor.TrySubmitMove(coord)`。轮到 AI 思考时，`HumanActor` 处于未挂起状态，会自动丢弃并返回 `false`。
- **双人本地对弈（Human vs Human）**：依据当前 `ViewState.CurrentPlayer`（由 `turn_started` 更新）路由到黑方或白方 `HumanActor.TrySubmitMove(coord)`。

### 5.2 控制栏按钮状态矩阵

UI 依据 `ViewState.ControllerState`、当前 `actorType`、对局模式及可悔步数（`undoable = moveCount - openingMoves.Length`）控制按钮可用性（防止无意义点击；最终并发安全与规则裁决仍由 `GameController` 兜底）：

| 控制按钮 | 对应指令 | `Idle` | `Playing`（轮到 Human） | `Playing`（轮到 AI） | `Finished` |
| :--- | :--- | :---: | :---: | :---: | :---: |
| **开始 / 新对局** | `StartNewGameAsync(black, white, config)` | 可用 | 可用（中止当前局） | 可用（中断 AI 并开新局） | 可用 |
| **重开本局** | `ResetAsync()` | 禁用 | 可用 | 可用（中断 AI 并重开） | 可用 |
| **悔棋** | `UndoAsync()` | 禁用 | 按模式可用（双人 `>=1`，人机 `>=2`，双机/联机禁用） | 仅人机且 `undoable >= 1` 可用（中断 AI 退 1 步） | 禁用 |
| **认输** | `ResignAsync(player)` | 禁用 | 可用（当前人类认输） | 人机模式可用（人类认输并中断 AI）；双机禁用 | 禁用 |

> **防连点**：点击任意异步控制按钮后，在对应 `Task` 完成前应临时禁用该按钮（或置为忙碌态），同时依赖 `GameController._opLock` 保证并发安全。

### 5.3 页面卸载与资源清理

UI 页面销毁或切换离开时，按以下顺序释放资源：
1. 调用所有 `subscribe`、`events.on` 返回的 `IDisposable.Dispose()`，立即切断事件回调，避免回调访问已卸载视图。
2. 若本页面独占 `GameController` 实例，调用 `await controller.DisposeAsync()` 停止后台主循环。
3. 释放由本页面创建的 `IDisposable` / `IAsyncDisposable` 参与者（如 `AIActor` 及其底层引擎）。
