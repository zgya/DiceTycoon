# 技术架构（Architecture）

> 原则：**服务器权威**。客户端只发 Intent（意图）；服务器调用 Shared 规则库执行，产出带递增 `seq` 的 GameEvent 序列并广播；客户端只负责播放事件。

---

## 1. 工程划分

| 工程 | 技术 | 职责 |
|---|---|---|
| **Shared** | netstandard2.1，纯 C#，**禁止引用 UnityEngine** | 配表代码与数据（Luban 生成）、协议（MessagePack）、规则引擎、效果系统、AI 决策 `IPlayerAgent` |
| Shared.Tests | xUnit | 规则、效果、AI 模糊测试 |
| **Server** | ASP.NET Core（.NET 10），WebSocket | 网关、登录、匹配、选角、对局房间、计时、托管、重连、战绩 |
| Server.Tests | xUnit + WebApplicationFactory + 虚拟时钟 | 集成测试 |
| BotClient | 控制台程序 | 真实走 WebSocket 协议的机器人，用于回归测试和压测 |
| Simulator | 控制台程序 | 直接调用 Shared 让 3 个 AI 对打 N 局，用于数值平衡 |
| **Client** | Unity 2022.3 LTS | 网络、事件播放器、表现、UI；以本地包方式引用 Shared |

```
Client ──WebSocket(MessagePack Envelope)──▶ Server ──调用──▶ Shared.Rules
BotClient ─────────同一协议──────────────▶ Server
Simulator ──────────直接调用──────────────────────────────▶ Shared.Rules
```

### 1.1 Shared 目录
```
Shared/
├─ Config/        Luban 生成的代码（禁止手改）
├─ Data/          Luban 生成的数据
├─ Protocol/      Envelope、MsgType、请求/响应/推送、Intent、GameEvent、Snapshot、ErrorCode
└─ Rules/
   ├─ GameState.cs、PlayerState.cs、PropertyState.cs
   ├─ GameEngine.cs          Start / Apply(intent) / ApplySystem(系统输入)
   ├─ TurnStateMachine.cs
   ├─ Economy.cs             租金、价格、总资产、自动变卖、破产
   ├─ Effects/               见 EffectSystem.md
   ├─ Visibility.cs          事件和快照脱敏
   ├─ IRandom.cs             可注入随机数（服务器用加密种子，测试用固定种子）
   └─ AI/IPlayerAgent.cs、DefaultAgent.cs
```

### 1.2 规则引擎接口（纯函数风格）
```csharp
public sealed class GameEngine {
    GameEngine(Tables tables, IRandom random);
    StepResult Start(GameSetup setup);                         // 创建对局：座位、角色、牌堆
    StepResult Apply(GameState s, int seat, Intent intent);    // 玩家意图；非法时返回错误码，状态不变
    StepResult ApplySystem(GameState s, SystemInput input);    // 服务器输入：托管状态变化、连接状态变化
}
public sealed class StepResult { ErrorCode Error; List<GameEvent> Events; }
```
- 引擎在一次 `Apply` 中会**一直推进状态**，直到再次需要玩家输入（`AwaitingInput`）或对局结束为止。
- 引擎**不知道时间**：超时由服务器决定，服务器在超时后调用 AI 生成一个 Intent，再交给 `Apply`。
- 事件的 `seq` 由引擎在 `GameState.NextSeq` 中递增分配。

---

## 2. 回合状态机

### 2.1 阶段 Phase
| Phase | 说明 | 允许的 Intent | 超时行为（15 秒） |
|---|---|---|---|
| `TurnStart` | 内部阶段：Buff 计时、拘留判定 | – | – |
| `PreRoll` | 掷骰前 | `RollDice`、`UseCard`、`UseSkill`、`CancelHosting` | AI 决策（可能先用卡/技能，最终一定会掷骰） |
| `Resolving` | 内部阶段：移动、落地结算、抽卡、交租、破产 | – | – |
| `AwaitBuy` | 停在买得起的无主地产上 | `BuyProperty`、`SkipBuy`、`CancelHosting` | AI 决策 |
| `Manage` | 整理阶段（有可升级且买得起的地产时才进入） | `Upgrade(tile)`（可多次）、`EndTurn`、`CancelHosting` | AI 决策（可能升级几次，然后 EndTurn） |
| `TurnEnd` | 内部阶段：清理本回合 Buff，切换到下一位存活玩家；一轮结束时轮数 +1；检查 30 轮上限 | – | – |
| `GameOver` | 对局结束 | – | – |

`CancelHosting` 任何时候都可以发送（不要求是自己的回合）。

### 2.2 状态转换
```mermaid
stateDiagram-v2
    [*] --> TurnStart
    TurnStart --> TurnEnd: 被拘留（跳过）
    TurnStart --> PreRoll
    PreRoll --> PreRoll: UseCard / UseSkill
    PreRoll --> Resolving: RollDice
    Resolving --> AwaitBuy: 停在无主地产且买得起
    Resolving --> Manage: 有可升级地产
    Resolving --> TurnEnd: 其他情况
    AwaitBuy --> Manage: Buy/Skip 后有可升级地产
    AwaitBuy --> TurnEnd: Buy/Skip 后无可升级地产
    Manage --> Manage: Upgrade
    Manage --> TurnEnd: EndTurn / 无可升级地产
    TurnEnd --> TurnStart: 下一位
    Resolving --> GameOver: 只剩 1 人
    TurnEnd --> GameOver: 第 30 轮结束
    GameOver --> [*]
```

### 2.3 校验规则
- 不是当前玩家 → `NotYourTurn`；当前阶段不允许 → `InvalidPhase`。
- 钱不够 → `NotEnoughCash`；目标不合法 → `InvalidTarget`；卡不在手牌中或不能主动使用 → `CardNotUsable`；技能已用过 → `SkillAlreadyUsed`。
- 升级：不是自己的地产 → `NotOwner`；满级或车站 → `CannotUpgrade`；本回合已经升过 → `AlreadyUpgradedThisTurn`。
- **任何非法 Intent 都不改变状态，也不产生事件。**

---

## 3. 协议

### 3.1 Envelope
所有 WebSocket 二进制帧都是一个 MessagePack 序列化的 Envelope：
```csharp
[MessagePackObject] public sealed class Envelope {
    [Key(0)] public MsgType Type;     // ushort 枚举
    [Key(1)] public uint ReqId;       // 请求由客户端自增；对应的响应原样带回；推送消息为 0
    [Key(2)] public byte[] Body;      // 对应消息的 MessagePack 字节
}
```
- `Intent`、`GameEvent`、`TargetArgs` 等多态类型使用 MessagePack `[Union]`。
- 所有响应都包含 `ErrorCode Error`（0 = Ok）。

### 3.2 MsgType 一览
| 范围 | 消息 | 方向 | 字段 |
|---|---|---|---|
| 1 | `HeartbeatReq` | C→S | `clientTimeMs` |
| 2 | `HeartbeatResp` | S→C | `serverTimeMs` |
| 10 | `LoginReq` | C→S | `deviceId`、`clientVersion`、`nickname?` |
| 11 | `LoginResp` | S→C | `error`、`playerId`、`token`、`nickname`、`activeGameId?`（有进行中的对局时给出，用于重连） |
| 12 | `KickedPush` | S→C | `reason`（`DuplicateLogin` / `ServerShutdown` / `Banned`） |
| 20 | `MatchStartReq` | C→S | `mapId` |
| 21 | `MatchStartResp` | S→C | `error`（`AlreadyInQueue` / `InvalidMap` / `AlreadyInGame`） |
| 22 | `MatchCancelReq` / 23 `MatchCancelResp` | 双向 | `error` |
| 24 | `MatchStatusPush` | S→C | `mapId`、`waitedMs`、`fillTimeoutMs`、`matchedCount` |
| 25 | `MatchFoundPush` | S→C | `matchId`、`mapId`、`players[] {seat, playerId, nickname, isAI}` |
| 30 | `CharSelectStartPush` | S→C | `matchId`、`deadlineMs`（服务器时间）、`availableCharacterIds[]` |
| 31 | `CharSelectReq` / 32 `CharSelectResp` | 双向 | `characterId` / `error`（`CharacterTaken` / `CharSelectClosed`） |
| 33 | `CharSelectUpdatePush` | S→C | `seat`、`characterId`（谁选了谁） |
| 34 | `CharSelectDonePush` | S→C | `assignments[] {seat, characterId, random}` |
| 40 | `IntentReq` | C→S | `gameId`、`intent`（Union） |
| 41 | `IntentResp` | S→C | `error`；成功时产生的事件通过 `GameEventsPush` 广播，不放在响应里 |
| 42 | `GameEventsPush` | S→C | `gameId`、`events[]`（每个都带 `seq`，已按接收者脱敏） |
| 43 | `ReconnectReq` | C→S | `gameId`、`lastSeq` |
| 44 | `ReconnectResp` | S→C | `error`、`mode`（`Delta` / `Snapshot`）、`events[]` 或 `snapshot` |
| 45 | `SnapshotPush` | S→C | `snapshot`（开局时、或服务器认为客户端需要重建时） |
| 90 | `ErrorPush` | S→C | `error`、`message` |

### 3.3 Intent（C→S，全部在 `IntentReq.intent` 中）
| Intent | 字段 | 允许阶段 |
|---|---|---|
| `RollDice` | – | PreRoll |
| `BuyProperty` | `tileIndex`（必须等于当前待购买格，防止误操作） | AwaitBuy |
| `SkipBuy` | – | AwaitBuy |
| `Upgrade` | `tileIndex` | Manage |
| `EndTurn` | – | Manage |
| `UseCard` | `cardInstanceId`、`args: TargetArgs` | PreRoll |
| `UseSkill` | `skillId`、`args: TargetArgs` | PreRoll |
| `CancelHosting` | – | 任何时候 |

`TargetArgs { int? playerSeat; int? tileIndex; int? number; }`

### 3.4 GameEvent（S→C）
所有事件都有公共字段：`seq`（同一局内从 1 开始连续递增）。座位用 `seat`（0–2）表示。

| 分类 | 事件 | 字段 |
|---|---|---|
| 对局 | `GameStarted` | `gameId`、`mapId`、`players[]`、`initialCash`（随机种子不下发） |
| | `RoundStarted` | `round` |
| | `TurnStarted` | `seat` |
| | `TurnSkipped` | `seat`、`reason`（Jailed） |
| | `AwaitingInput` | `seat`、`phase`、`deadlineMs`、`options`（可购买的格子和价格、可升级格子和费用、可用手牌和技能及其**合法目标** `cardTargets`/`skillTargets`；只对本人完整，其他人只看到 phase 和 deadline） |
| | `TurnEnded` | `seat` |
| | `GameOver` | `reason`（LastSurvivor / MaxRounds）、`rankings[] {seat, totalAssets, cash, bankruptRound?}`、`stats` |
| 移动 | `DiceRolled` | `seat`、`values[]`、`total`、`fixed`（是否为指定点数） |
| | `PlayerMoved` | `seat`、`from`、`path[]`、`to`、`kind`（Walk / Teleport / Backward） |
| | `PassedStart` | `seat`、`reward` |
| | `SentToJail` / `ReleasedFromJail` | `seat` |
| 金钱 | `MoneyChanged` | `seat`、`delta`、`cash`、`reason`（StartReward / Tax / Card / Skill / Sell / …） |
| | `RentPaid` | `fromSeat`、`toSeat`、`tileIndex`、`baseAmount`、`amount` |
| | `RentWaived` | `fromSeat`、`toSeat`、`tileIndex`、`sourceId` |
| 地产 | `PropertyBought` | `seat`、`tileIndex`、`price` |
| | `PropertyUpgraded` / `PropertyDowngraded` | `seat`、`tileIndex`、`level`、`cost/refund` |
| | `PropertyOwnerChanged` | `tileIndex`、`fromSeat?`、`toSeat?`、`reason`（ForceBuy / Sold / Bankrupt） |
| | `MonopolyChanged` | `seat`、`colorGroupId`、`gained` |
| 卡牌 | `CardDrawn` | `seat`、`deck`、`cardId?`（手牌卡对其他人为 null）、`toHand` |
| | `CardAddedToHand` | `seat`、`cardInstanceId?`、`cardId?`（只发给本人；其他人只看到 `handCount`）、`handCount` |
| | `CardDiscarded` | `seat`、`cardId`、`reason`（HandFull / Used / Bankrupt） |
| | `CardUsed` | `seat`、`cardId`、`args`（公开） |
| | `DeckReshuffled` | `deck`、`count` |
| 技能/效果 | `SkillUsed` | `seat`、`skillId`、`args` |
| | `EffectApplied` | `sourceKind`、`sourceId`、`effectType`、`ownerSeat`、`targetSeats[]`、`tileIndex?`、`value`、`textKey` |
| | `BuffAdded` / `BuffRemoved` | `buffInstanceId`、`buffId`、`targetSeat?`、`tileIndex?`、`rounds` |
| 破产 | `AutoSellStarted` | `seat`、`needed` |
| | `PlayerBankrupt` | `seat`、`creditorSeat?`、`rank` |
| 状态 | `HostingChanged` | `seat`、`hosted`、`reason`（Timeout / Disconnected / Manual / Reconnected） |
| | `ConnectionChanged` | `seat`、`online` |

### 3.5 错误码 ErrorCode
`Ok=0`、`Unknown`、`VersionMismatch`、`TokenInvalid`、`NotLoggedIn`、`RateLimited`、`AlreadyInQueue`、`AlreadyInGame`、`InvalidMap`、`NotInQueue`、`CharacterTaken`、`CharSelectClosed`、`GameNotFound`、`NotInGame`、`NotYourTurn`、`InvalidPhase`、`NotEnoughCash`、`InvalidTarget`、`CardNotUsable`、`SkillAlreadyUsed`、`NotOwner`、`CannotUpgrade`、`AlreadyUpgradedThisTurn`、`WrongTile`。

---

## 4. 可见性与脱敏

| 信息 | 本人 | 其他人 |
|---|---|---|
| 手牌内容（cardId、instanceId） | ✔ | ✘（只看到张数） |
| 抽到的手牌卡 | ✔ | ✘（只看到“抽到一张手牌”） |
| 抽到的即时卡 | ✔ | ✔ |
| 使用的卡 | ✔ | ✔ |
| 牌堆顺序、随机种子 | ✘ | ✘（只在服务器） |
| `AwaitingInput.options` | ✔ | ✘ |

- `Visibility.Redact(event, viewerSeat)` 返回该观看者能看到的版本；**脱敏后的事件 seq 不变**，保证各端 seq 连续。
- 快照：`Snapshot.For(state, viewerSeat)` 同样脱敏。

### 4.1 Snapshot 结构
```
GameSnapshot {
  gameId, mapId, seq（最后一个事件的 seq）, round, currentSeat, phase,
  pending { seat, phase, deadlineMs, options? },
  players[] { seat, playerId, nickname, isAI, characterId, cash, position, jailTurns,
              handCount, hand[]?（仅本人）, activeSkillUsed, bankrupt, rank?, hosted, online, buffs[] },
  properties[] { tileIndex, ownerSeat?, level, buffs[] },
  decks { chanceCount, fateCount },
  upgradedThisTurn[]
}
```

---

## 5. 服务器设计

### 5.1 模块
| 模块 | 职责 |
|---|---|
| `Gateway` | `/ws` WebSocket；Envelope 编解码；心跳（30 秒没有任何消息就断开）；限流：每个连接每秒最多 5 条消息，超出返回 `RateLimited` |
| `Auth` | 游客登录：设备 ID → PlayerId + Token；SQLite（EF Core）；同一账号重复登录时踢掉旧连接；预留 `IAuthProvider` |
| `Matchmaker` | 按地图分队列；凑满 3 人立即成局；队首等待满 30 秒由 AI 补位；可取消；匹配中断线视为取消；同一玩家不能重复排队 |
| `CharSelect` | 10 秒选角，先选先得，超时随机分配，AI 随机选剩余角色 |
| `GameRoom` | 每局一个，持有 `GameState`；**所有输入进入同一个 `Channel<RoomCommand>` 串行执行**（Intent、超时、连接变化、托管取消），房间内部没有锁 |
| `GameRoomManager` | 创建和查找房间、玩家 → 房间的映射、结束后销毁 |
| `Persistence` | 战绩写入 SQLite |

所有时间相关的逻辑都使用 `ITimeProvider`（.NET 8+ 的 `TimeProvider`），测试中用虚拟时钟。

### 5.2 一局的生命周期
匹配成功 → 选角（10 秒，所有真人选完提前结束）→ `GameEngine.Start` → 广播第一批事件（从 `GameStarted` 开始，seq 从 1 起）→ 循环：等待输入 / 超时 / AI 行动 → `GameOver` → 写战绩 → 玩家立即可以重新匹配 → 房间保留 60 秒（供重连查看结算页）后销毁。

开局不发 `SnapshotPush`：客户端从 `GameStarted` 和后续事件建立场面；`SnapshotPush` 留给以后服务器主动要求客户端重建的场景。

实现对应 `Server/` 目录：`Gateway/`（ConnectionHandler、Session、SessionManager）、`Auth/`、`Matching/`（Matchmaker、CharSelectService）、`Game/`（GameRoom、GameRoomManager）、`Data/`（ServerDb）；参数集中在 `ServerSettings`（从配表读取）。

### 5.3 计时与动画预算
- 引擎产出 `AwaitingInput` 时，服务器计算 `deadline = now + 本批事件的表现时长预算 + 15 秒`，写入事件后再广播。
- 表现时长预算 = 按事件类型累加 constants 表中的估算值（例如 DiceRolled 1200 ms，每走一格 250 ms），上限 8 秒。这样客户端看完动画后仍然有完整的 15 秒。
- 客户端倒计时以 `deadlineMs - 服务器时间偏移` 为准（偏移由心跳计算）。

### 5.4 超时与托管
```
超时触发 → agent.Decide(view, pending) 得到 Intent → Apply
         → 该玩家连续超时次数 +1；达到 2 次 → HostingChanged(hosted=true, Timeout)
托管中（或 AI 玩家）：进入 AwaitingInput 后等待 本批表现预算 + 思考延迟（ai_config 的 thinkDelayMin/MaxMs，1–2 秒）→ AI 行动
托管玩家发出任意有效 Intent 或 CancelHosting → HostingChanged(hosted=false, Manual)，连续超时次数清零
```
- AI 产出的 Intent 和玩家的 Intent 走**完全相同**的 `Apply` 路径。
- AI 只能看到该座位的脱敏视图，不能偷看别人的手牌。

### 5.5 断线与重连
- 断线（心跳超时或 socket 关闭）→ `ConnectionChanged(online=false)` + 立即托管（reason=Disconnected）；席位保留 120 秒。
- 120 秒后仍未重连：席位释放，由 AI 托管到本局结束；该玩家不再属于这局（登录时 `activeGameId` 为空，`ReconnectReq` 返回 `NotInGame`），可以开始新的匹配。
- 同号重复登录：旧连接收到 `KickedPush(DuplicateLogin)` 后被关闭，按断线处理；新连接需要发送 `ReconnectReq` 才会重新绑定座位（之前发 Intent 返回 `NotInGame`）。
- 重连流程：
  1. `LoginReq` → `LoginResp.activeGameId` 不为空
  2. `ReconnectReq{gameId, lastSeq}`
  3. 如果 `最新 seq - lastSeq ≤ 50` 并且 lastSeq > 0 → `mode=Delta`，补发 `lastSeq+1..最新` 的脱敏事件
  4. 否则 → `mode=Snapshot`，发送脱敏快照，客户端跳过动画直接重建场面
  5. `ConnectionChanged(online=true)` + `HostingChanged(hosted=false, Reconnected)`
- 服务器在内存中保存每局完整的事件日志（一局约 1000–2000 个事件，大小可以接受）。

### 5.6 匹配补位
- 队列按 `mapId` 分开，记录队首玩家的入队时间。
- 每次有玩家入队或定时器触发（每 500 ms 检查一次）：
  - 人数 ≥ 3 → 取最先入队的 3 人成局
  - 队首等待 ≥ `matchFillTimeoutSec`（30 秒）→ 取当前所有人（最多 3 人），不足的部分用 AI 补满
- AI 玩家：`playerId = "ai-{guid}"`，昵称从配表名单中随机取，`isAI = true`。

### 5.7 安全
- 客户端不能指定点数、金额、目标结果，只能提交意图和选择参数，服务器全部重新校验。
- 随机数只在服务器生成；牌堆顺序不下发。
- 同一账号只允许一个连接；`IntentReq.gameId` 必须是该玩家所在的对局。
- 调试接口 `/debug/ping`、`/debug/replay/{gameId}` 只在 `Server:EnableDebugApi = true` 时注册（Development 环境默认打开，正式环境关闭），并且回放只提供已经结束、写入战绩的对局（回放含随机种子）。

### 5.8 客户端场面模型与回放
- **`Shared/Client/ClientGame`**：从 `GameStarted`（或重连快照）开始，按 seq 逐条应用收到的脱敏事件，维护一份与 `Visibility.Snapshot(state, 本座位)` 完全一致的快照；只记账、不运行规则（金额、位置、名次都来自事件）。BotClient 用它重建 `GameView`，Unity 客户端以后用它做界面数据源。`ClientGameTests` 在每一批事件后与服务器快照逐字节比对。
  - 为此 `GameStartedEvent` 追加了开局牌堆张数（Key 5、6），`SentToJailEvent` 追加了拘留回合数（Key 2）。
- **回放**：`RecordingGame` 包装引擎，记录随机种子和每一次成功的输入（Intent、托管、在线变化）；`ReplayRunner.Run` 重放得到完全相同的事件。服务器把回放写进战绩（`GameRecords.Replay`）。
- **结果核对**：BotClient 每局结束后下载回放，用 Shared 直接重放，与自己从网络收到的事件逐条比对（截止时间除外），再比对最终场面。

### 5.9 联网回归测试
`powershell -ExecutionPolicy Bypass -File tools\regression.ps1`：用临时数据库启动服务器（补位等待 3 秒、AI 思考 10–30 ms、表现预算 ×0、放宽限流），依次运行：
1. 3 个机器人 × 30 局，每局 10% 概率随机断线重连（补发和快照两种路径都会走到）
2. 1 个机器人 × 10 局（AI 补 2 人）、2 个机器人 × 10 局（AI 补 1 人）
3. 30 个机器人同时排队 × 1 局：必须正好分成 10 局、每局 3 个真人、没有人被重复分配

通过条件：0 异常、0 卡死、所有对局与 Shared 重放逐条一致、服务器日志没有错误。服务器参数可以用 `--Server:Settings:<属性>=<值>` 覆盖（见 `ServerSettings`）。

---

## 6. AI 决策（IPlayerAgent）

```csharp
public interface IPlayerAgent {
    // 纯函数：同样的输入得到同样的输出（需要随机时使用传入的 IRandom），毫秒级返回，没有副作用
    Intent Decide(GameView view, PendingInput pending, IRandom random);
}
```
- 只有**一套**实现 `DefaultAgent`（中等水平、像正常玩家），参数来自 `ai_config` 表。
- `GameView` = 该座位的脱敏视图（与快照同源）。
- 复用在 4 个地方：

| 用途 | 调用方 |
|---|---|
| ① 超时/掉线托管 | Server.GameRoom |
| ② 数值平衡 | Simulator（直接调用引擎，没有网络） |
| ③ 联网测试 | BotClient（从收到的事件重建 GameView） |
| ④ 匹配补位 | Server.GameRoom（AI 座位的每一步） |

- 决策要点：保留安全现金线（与场上最高租金有关）；优先凑齐色组、阻止对手垄断；整理阶段优先升级垄断色组；手牌卡和技能按 `ai_config` 中的阈值使用。
- 模糊测试：随机生成 1 万个合法状态，`Decide` 的结果交给 `Apply` 必须是合法的。

---

## 7. 客户端要点
- `Net`：连接、指数退避重连、心跳与时钟偏移、主线程派发、请求-响应按 `ReqId` 匹配、断线后自动走重连协议。
- `EventPlayer`：按 seq 入队，发现缺号时请求重连补发；逐个交给 `IEventPresenter`（返回 UniTask）；播放期间锁定输入；积压事件超过阈值时加速；收到快照时清空队列，直接重建场面。
- `AssetService`：按资源名加载 Sprite/AudioClip/场景，YooAsset 实现（热更新见 docs/HotUpdate.md）。
- 客户端**不运行规则**，只读取配表数据用于显示（地名、价格、租金表）。

### 7.1 工程结构（Client/Assets）
| 位置 | 内容 |
|---|---|
| `Scripts/`（程序集 `DiceTycoon.Client`） | `Core/`（App 服务定位、AppSettings、ConfigBundle）、`Net/`（NetClient）、`Services/`（MatchService、GameSession）、`Presentation/`（EventPlayer、Tween、事件表现）、`Board/`（棋盘、棋子、镜头）、`AssetLoading/`、`UI/`、`Scenes/` |
| `Scripts/Editor/`（`DiceTycoon.Client.Editor`） | `UIBuilder`：菜单 **Tools/Build UI** |
| `Tests/PlayMode/` | 联网 PlayMode 测试（需要本机服务器） |
| `Prefabs/UI/`、`Prefabs/Board/`（Tile、Pawn）、`Scenes/`、`GameData/ConfigBundle.asset` | **由 Tools/Build UI 生成**，不要手改；改布局就改 `UIBuilder` 再重新生成 |

第三方：UniTask 2.5.11、NativeWebSocket（upm 分支，固定提交）走 `Packages/manifest.json` 的 git 地址；MessagePack 走 NuGetForUnity；DOTween 需手动从 Asset Store 导入（提示词⑧开始用，目前代码不依赖它）。

### 7.2 启动与场景
- `Launch`（AOT 启动器：检查并下载热更新、加载热更新 DLL，见 docs/HotUpdate.md）→ `Boot` → `App.EnsureInitialized()`（加载配表、创建常驻 `App` 物体上的 `NetClient`、`MatchService`、`GameSession`）→ `Lobby` → `Game`。
- Build Settings 只有 `Launch`；Boot/Lobby/Game 在 YooAsset 资源包里，切场景统一用 `App.LoadSceneAsync`。
- 直接运行 Lobby/Game 场景也会按需初始化（此时资源改由 `EditorAssetService` 从 AssetDatabase 加载）。
- 配表 `.bytes` 在 Shared 包里，包内资源只有被引用才会打包，所以由 `GameData/ConfigBundle` 统一引用（它在热更新资源包里）。
- Canvas：Screen Space Overlay，CanvasScaler 参考分辨率 1920×1080，按宽度匹配（match = 0）。

### 7.3 Net（`NetClient`）
- 状态：`Offline → Connecting → LoggingIn → Online`。登录成功后，意外断线进入 `Reconnecting`。
- NativeWebSocket 的消息在 `Update` 里 `DispatchMessageQueue`，因此所有回调都在主线程。
- 请求-响应按 `ReqId` 匹配，同一 ReqId 的 `ErrorPush` 视为失败（抛 `NetException`）。没有对应请求的消息按类型派发给 `On<T>()` 订阅者。
- 心跳：每 5 秒一次，同时 NTP 式对时（`ServerClock.NowMs`，倒计时都用它）。15 秒收不到任何消息就主动断开重连。
- 重连：指数退避 0.5s × 2ⁿ，封顶 10s，加 ±20% 抖动。连上后用同一 DeviceId 重新登录，触发 `LoggedIn(isReconnect: true)`：
  - `GameSession` 收到 `ActiveGameId` 后发 `ReconnectReq(lastSeq)`，应用补发的事件，或用快照重建 `ClientGame`；
  - `MatchService` 发现自己在排队中，则提示“匹配已取消”（断线时服务器已把玩家移出队列）。
  - 被踢（`KickedPush`）或重连时登录被拒，则不再重连。
- `MatchService` 常驻订阅匹配/选角推送：服务器会在 `MatchStartResp` 之前推送 `MatchFound`，所以不能等界面打开才订阅。
- `GameSession` 跨场景缓存对局事件。正在等 `ReconnectResp` 时收到的推送直接丢弃：它们已经包含在响应里，因为房间是串行处理的。

### 7.4 AssetService 与占位图
- 资源名就是地址，规则见 CLAUDE.md 规则 9。`IAssetService` 提供异步加载、引用计数释放和场景加载。
- 实现：`YooAssetService`（YooAsset 按文件名寻址）。资源放在 `Assets/GameRes/<类别>/<资源名>`，例如 `GameRes/ui/ui_common_button_01.png`，导入类型设为 Sprite。没有经过启动器时（编辑器直接运行其他场景、PlayMode 测试），用 `EditorAssetService`（AssetDatabase，寻址规则相同）。
- 生成的所有图片都挂 `ArtImage`（资源名 + 纯色占位）。找不到资源就保持纯色；放入同名正式图后自动替换，不用改 Prefab。
- 文字暂用内置 `LegacyRuntime.ttf`（动态字体，中文走系统字体回退），以后整体换成 TextMeshPro 加中文字体资源。
- 世界空间的图片（格子、棋子、棋盘底图）挂 `ArtSprite`，机制与 `ArtImage` 相同。占位形状（菱形、圆、方块）在运行时生成；正式图按宽度对齐占位尺寸。

### 7.5 棋盘与事件播放（EventPlayer）
- **两份场面模型**：
  - `GameSession.Game` 是最新的服务器状态，收到事件就应用；
  - `EventPlayer.Presented` 是"已经播放到的场面"，界面（棋盘、HUD）一律按它显示。
  - 两者都是 `ClientGame`，都只应用事件、不运行规则。
- **播放流程**：
  1. 事件按 seq 入队；
  2. 对每个事件调用对应的 `IEventPresenter.PresentAsync(e, model, ct)`，此时 model 还停在事件之前；
  3. 播放结束后把事件应用到 `Presented`，并触发 `EventFinished`，界面按新场面幂等同步（`BoardView.SyncFrom`）。
  
  动画只负责过程，最终画面由同步保证；没有登记表现的事件直接应用。
- **加速**：积压超过 3 个开始加速（最高 ×4）；超过 40 个直接跳过动画（`Tween.Instant`）。单个表现最长 10 秒，超时会跳过，但事件照常应用。
- **快照**（重连或断档）：取消当前动画、清空队列，用快照副本重建 `Presented` 并触发 `Rebuilt`，界面整体重建（正在动画中的棋子也强制放到位）。`ClientGame` 会原地修改快照，所以交出去前要用 `GameSession.CloneSnapshot()` 复制一份。
- **输入锁**：`EventPlayer.InputLocked` 在播放中或队列非空时为 true，操作界面（§7.6）据此决定能否操作。
- **跨场景**：`EventPlayer` 常驻在 `App` 上。Game 场景 `Attach(presenters)` 后开始播放，卸载时 `Detach`。切场景期间事件留在队列里。
- **时长**：在配表 `animBudgetMs` 的预算以内：骰子 0.75 秒加落定（预算 1200ms），每格 0.2 秒（预算 250ms）。服务器按预算等待，所以正常情况下不会积压。
- **补间**：全部走 `Presentation/Tween`（目前用 UniTask 实现，以后接 DOTween 只改这一个文件），并受全局 `Speed`、`Instant` 控制。
- **棋盘**：
  - 格子坐标来自 `TbTile.gridX/gridY`（9×9 方环），按 2.5D 等距投影换算：`x = (gx−gy)·W/2`，`y = (gx+gy)·H/2`，W=2、H=1，棋盘中心在原点。投影后棋子在屏幕上顺时针前进。
  - 排序：越靠下越后画；格子整体在棋子下面；棋子跳起时按地面位置排序。
- **镜头**（`BoardCamera`，正交）：
  - 双指缩放、单指拖拽（编辑器里用滚轮和鼠标拖拽）；
  - 平滑跟随当前玩家或移动中的棋子；
  - 手动操作后 4 秒内不自动跟随，轮到新玩家时立即恢复。

### 7.6 玩法界面（GamePlayUI）
- **结构**：`GameController`（场景接线）→ `GamePlayUI`（普通类，交互逻辑）+ `BoardPresenters` / `PlayPresenters`（事件表现）。所有界面组件都在 `GameHud.prefab` 里，由 Tools/Build UI 生成。
- **能否操作** = 轮到自己 && `!InputLocked` && 在线 && 没有请求在途 && 上次被接受的 Intent 之后已经收到新事件（防连点：服务器先回 `IntentResp` 再推事件）。
- **选项全部来自服务器**：买地价格 `BuyPrice`（已含折扣）、可升级地产 `Upgrades`、可用手牌 `UsableCardInstanceIds`、技能 `CanUseSkill`，以及卡牌/技能的合法目标 `CardTargets` / `SkillTargets`（`TurnFlow.BuildOptions` 用规则引擎算好）。客户端的选择模式只高亮这些候选，不判断合法性。只有一个空目标时直接发送，不进入选择模式。
- **选择模式**：顶部提示条列出候选按钮；选地产也可以点棋盘上高亮的格子（`BoardCamera.Tapped` → `BoardView.TileAt` 菱形命中），选对手也可以点玩家栏。
- **展示用数值**：总资产用 `ClientGame.TotalAssetsAll()`、格子当前租金用 `ClientGame.DisplayRent()`，内部调用与服务器相同的 `Economy` 公式（只读，不产生结果）；`ClientGameTests` 校验总资产与服务器一致。
- **本局数据**：`GameSession.Stats`（`Shared/Client/GameStats`）按收到的事件累加；中途用快照恢复时标记为不完整。
- **错误处理**：`InvalidPhase` / `NotYourTurn`（超时竞争）只弹 Toast；其他错误码弹 `MessageDialog`。被踢、重连被拒、断线期间对局结束也弹窗并提供“返回大厅”。
- **断线**：`ReconnectOverlay` 在重连中或等待 `ReconnectResp` 时遮住全部输入。托管时显示 `HostingBar`，点击发 `CancelHosting`。
- **结算**：`GameOver` 表现结束后打开 `ResultPanel`（排名来自 `GameOverEvent`；快照恢复时按快照名次）。“再来一局”设置 `App.RematchMapId`，回到大厅后自动用同一张地图开始匹配。
- **头像表情**：配表 `avatarArt` 是前缀，`ArtNames.Avatar(prefix, mood)` 拼 `_01`–`_04`；收租得意、交租惊讶、破产哭泣，几秒后恢复。

### 7.7 音频、特效与棋子动作（提示词 ⑪）
- **AudioService**（挂在 App 物体上，跨场景）：BGM 两个 AudioSource 交叉淡入淡出；音效用 12 个 AudioSource 的对象池，都在用时抢占最早开始的那个；音量存在 `AppSettings`（PlayerPrefs），大厅设置界面拖动即生效、取消恢复。
- **事件 → 音效在配表 `TbSound`（sound.xlsx）**，按“触发键”查：
  - 事件类名（`DiceRolledEvent`）：`EventPlayer.EventStarted` 在事件开始播放时自动触发，跳过动画的追赶阶段不出声；
  - `事件类名.场合`（`PlayerMovedEvent.Hop`、`TurnStartedEvent.Mine`、`MonopolyChangedEvent.Gained`）：由表现层 `PresentationContext.Sfx` 触发；
  - `Ui.Tap`（`UiClickSound`，UIFactory 创建的按钮都带）、`Ui.Tick`（轮到自己时倒计时最后 5 秒）、`Ui.Error`；`Bgm.Lobby` / `Bgm.Game` / `Bgm.Win` / `Bgm.Lose`（对局 BGM 优先用 `TbMap.bgm`）。
  - 表里没有的触发键直接静音，所以加音效、换音效只改表；`ConfigTableTests` 检查触发键对应真实事件、资源名合规。
- **音频资源**：`tools/audio_gen.py` 用 Python 标准库合成（可复现），输出到 `GameRes/sfx|bgm/<资源名>.wav`；换成外部音频时覆盖同名文件即可。导入参数由 `AudioImportSettings` 设置（BGM 流式 + Vorbis，音效加载时解压 + ADPCM，都转单声道）。
- **VfxService**（Game 场景运行时创建）：购买星星、升级光柱、破产灰烟，粒子系统在代码里创建，每种一个对象池；贴图是 `fx_*` 正式图，材质复制项目默认的精灵材质（URP 2D）。金币拖尾在 `CoinFlyLayer`：HUD 是 Screen Space Overlay，粒子画不上去，用池化的 Image 实现。
- **PawnAnimator**（Pawn.prefab）：待机呼吸（三个棋子错开相位）、开心蹦两下、惊讶一跳、沮丧压扁歪头；由 `PresentationContext.Mood` 和头像表情同时触发，移动开始时打断。全部用项目的 `Tween`（受 EventPlayer 加速 / 跳过控制），没有引入 DOTween；棋子是单张立绘，不需要 2D Animation 绑骨。

### 7.8 手机适配与打包（提示词 ⑫）
- **安全区**：每个界面 Prefab 的根节点挂 `SafeAreaFitter`（Tools/Build UI 自动添加），按 `Screen.safeArea` 缩进，避开横屏左右两侧的刘海 / 挖孔；名为 `Background` / `Mask` / `Dim` 的全屏节点登记为 `fullScreen`，反向撑开铺满整屏。Player Settings 打开 `renderOutsideSafeArea`。编辑器里用 Device Simulator 预览。
- **屏幕比例**：`CanvasScaler` 用 `Expand`（参考 1920×1080）：长屏横向变宽、平板纵向变高，画布永远不小于 1920×1080，按锚点排布的界面不会挤压重叠。棋盘镜头在宽高比变化时重算“全图”大小。
- **切后台**：`AudioService` 暂停全部声音；`NetClient` 记录离开时长，超过 `ResumeReconnectAfter`（8 秒）回来时直接断开重连（重新登录 → `ReconnectReq` 拿快照），较短则立即发心跳。服务器侧照常按心跳超时判掉线、托管、保留席位 120 秒。
- **Android 返回键**（`KeyCode.Escape`）：大厅——关设置 / 取消匹配，否则 2 秒内连按两次退出；对局——依次关弹窗、卡牌详情、格子 / 玩家详情、选择模式，都没有时询问“退出游戏？”（回大厅只是客户端行为、服务器不知道，所以对局中不提供；退出后按掉线处理，重新打开自动回到这局）；结算后或已断线回大厅。
- **性能**：精灵按类别打进 Sprite Atlas V2（ArtSync 生成，`Assets/Art/Atlases`），Android 用 ASTC 6x6 / 8x8；音频导入见 §7.7。HUD 和操作界面每帧只更新倒计时与现金滚动，其余文字在场面 seq / 网络 / 选择状态 / 剩余秒数变化时才重建（`GameHud.Refresh`、`GamePlayUI.Stamp`），避免每帧 GC。粒子取图走 Sprite 模式（精灵在图集里时 `sprite.texture` 是整张图集）。
- **打包**：`BuildScript.BuildAndroidDev`（全局命名空间）设置 Player Settings（包名 `com.dicetycoon.client`、IL2CPP、ARM64、最低 API 24、强制网络权限、只允许横屏、ASTC），重新生成 ConfigBundle 后打开发版 APK 到 `Client/Builds/Android/`。真机测试清单见 `docs/真机测试清单.md`。

---

## 8. 时序图：一个完整回合

```mermaid
sequenceDiagram
    autonumber
    participant A as 客户端 A（当前玩家）
    participant S as Server.GameRoom
    participant R as Shared.GameEngine
    participant O as 客户端 B / C

    S->>A: GameEventsPush [TurnStarted(A), AwaitingInput(PreRoll, deadline)]
    S->>O: 同上（AwaitingInput 已脱敏）
    Note over A: 播放动画后显示“掷骰”按钮，15 秒倒计时
    A->>S: IntentReq(UseCard 弹簧鞋)
    S->>R: Apply(seat A, UseCard)
    R-->>S: [CardUsed, BuffAdded(dice_three), AwaitingInput(PreRoll)]
    S-->>A: IntentResp(Ok)
    S->>A: GameEventsPush（完整版）
    S->>O: GameEventsPush（脱敏版）
    A->>S: IntentReq(RollDice)
    S->>R: Apply(seat A, RollDice)
    R-->>S: [DiceRolled, PlayerMoved, PassedStart, MoneyChanged, AwaitingInput(AwaitBuy)]
    S->>A: GameEventsPush
    S->>O: GameEventsPush
    Note over A: 播放骰子 → 移动 → 购买面板
    A->>S: IntentReq(BuyProperty 14)
    S->>R: Apply
    R-->>S: [PropertyBought, MoneyChanged, AwaitingInput(Manage)]
    S->>A: GameEventsPush
    S->>O: GameEventsPush
    alt 15 秒内没有操作
        S->>R: DefaultAgent.Decide → Apply(EndTurn)
        R-->>S: [TurnEnded(A), TurnStarted(B), AwaitingInput(B, PreRoll)]
        Note over S: A 连续超时次数 +1（达到 2 次时追加 HostingChanged）
    else 玩家点击结束回合
        A->>S: IntentReq(EndTurn)
        S->>R: Apply
        R-->>S: [TurnEnded(A), TurnStarted(B), AwaitingInput(B, PreRoll)]
    end
    S->>A: GameEventsPush
    S->>O: GameEventsPush
```
