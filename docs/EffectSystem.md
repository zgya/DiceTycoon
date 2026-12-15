# 效果系统设计（EffectSystem）

> 目标：技能、卡牌、地块事件、Buff 共用**同一套**“触发器 + 条件 + 效果列表”模型，**绝大多数新内容只改配表就能加**。
> 代码位置：`Shared/Rules/Effects/`；配表结构见 ConfigTables.md。

---

## 1. 核心模型

```
EffectRule（规则）
├─ trigger     : TriggerType          何时检查
├─ conditions  : List<ConditionDef>   全部满足才执行（多态 bean，带参数）
├─ target      : TargetSpec           作用于谁 / 哪块地 / 哪个数字
└─ effects     : List<EffectDef>      依次执行（多态 bean，带参数）
```

**效果来源（Source）**都挂着一组 `EffectRule`：

| 来源 | 配表 | 规则何时有效 |
|---|---|---|
| 角色被动技能 | skills（kind=Passive） | 整局一直有效 |
| 角色主动技能 | skills（kind=Active） | 只在 `UseSkill` 时以 `OnUse` 触发一次 |
| 即时卡 | cards（useMode=Instant） | 抽到时以 `OnDraw` 触发 |
| 手牌·主动卡 | cards（useMode=HandActive） | `UseCard` 时以 `OnUse` 触发 |
| 手牌·自动卡 | cards（useMode=HandAuto） | 在手牌中时，对应触发器满足条件就自动使用并消耗 |
| 地块事件 | tiles（landRules） | 停在该格时以 `OnLand` 触发（税务格就是这样配置的） |
| Buff | buffs | 挂在玩家或地产上，持续期间有效 |

---

## 2. 触发上下文 TriggerContext

所有触发器都会收到同一个上下文对象，效果可以读取或修改它：

| 字段 | 说明 |
|---|---|
| `Owner` | 规则的拥有者（技能/手牌/Buff 属于谁；地块事件时为落地玩家） |
| `Subject` | 触发事件的主体（交租的人、移动的人……） |
| `Other` | 事件的另一方（例如收租人） |
| `TileIndex` | 相关格子（落地格、交租的地产） |
| `Amount` | 可修改的数值（租金、价格、奖励、骰子数……） |
| `Cancelled` | 设为 true 会取消该动作（免租、免拘留） |
| `Args` | 玩家在 `UseCard/UseSkill` 中提交的目标参数（`TargetArgs`） |
| `Source` | 来源（类型 + ID），用于产出 `EffectApplied` 事件，供客户端飘字 |

---

## 3. 首版触发器 TriggerType

| 触发器 | 触发时机 | Subject | 可改 Amount | 可取消 |
|---|---|---|---|---|
| `OnUse` | 主动使用卡/技能 | 使用者 | – | – |
| `OnDraw` | 抽到即时卡 | 抽卡人 | – | – |
| `OnLand` | 落地结算（地块规则 + 玩家被动/Buff） | 落地玩家 | – | – |
| `OnTurnStart` | 回合开始（拘留判定之前） | 当前玩家 | – | – |
| `OnRoundStart` | 每轮开始（Buff 计时在这里递减） | 每位存活玩家 | – | – |
| `OnBeforeRoll` | 掷骰前，决定骰子数量/固定点数 | 当前玩家 | 骰子数 | – |
| `OnPassStart` | 经过或停在起点，发奖励前 | 当前玩家 | 奖励金额 | ✔ |
| `OnBeforeBuy` | 购买无主地产，付款前 | 购买者 | 价格 | – |
| `OnBeforeCollectRent` | 计算租金：收租方一侧 | 收租人 | 租金 | ✔ |
| `OnBeforePayRent` | 计算租金：付租方一侧 | 付租人 | 租金 | ✔ |
| `OnBeforeSentToJail` | 被送往拘留所之前 | 被拘留者 | – | ✔ |

> 地产上的 Buff（例如“修路围挡”“招牌爆款”）在 `OnBeforeCollectRent` 中按**被交租的那块地产**收集；玩家身上的 Buff 和被动按 `Subject` 收集。

---

## 4. 首版效果 EffectDef（全部带参数）

### 4.1 金钱
| 效果 | 参数 | 说明 |
|---|---|---|
| `GainMoney` | amount | 目标从银行获得 |
| `PayBank` | amount | 目标付给银行（钱不够走破产流程） |
| `PayPercentOfAssets` | percent, min | 付总资产的百分比给银行（奢侈税） |
| `CollectFromEach` | amount | 每位其他存活玩家付给 Owner |
| `PayToEach` | amount | Owner 付给每位其他存活玩家 |
| `PayPerBuildingLevel` | perLevel | 按目标的建筑总级数付给银行 |
| `GainPerProperty` | perProperty | 按目标拥有的地产数（含车站）获得 |
| `TransferRichestToPoorest` | amount | 现金最多者付给现金最少者 |

### 4.2 移动
| 效果 | 参数 | 说明 |
|---|---|---|
| `MoveSteps` | steps（可为负） | 逐格移动；向前经过起点触发 `OnPassStart`；移动结束后执行落地结算 |
| `MoveToNearest` | tileType | 向前移动到最近的指定类型格子，然后落地结算 |
| `MoveToTile` | tileType 或 index | 向前移动到指定格子，然后落地结算 |
| `SendToJail` | – | 触发 `OnBeforeSentToJail`，没有被取消就直接传送到拘留所，并设置跳过回合数 |

### 4.3 骰子
| 效果 | 参数 | 说明 |
|---|---|---|
| `SetDiceCount` | count | 本回合掷骰的骰子数量（写入回合临时状态） |
| `SetFixedDice` | – | 本回合只掷 1 颗骰子，点数取 `Args.Number` |

### 4.4 地产
| 效果 | 参数 | 说明 |
|---|---|---|
| `UpgradeProperty` | levels, free | 目标地产升级（free=true 时不花钱，也不占“每回合升 1 级”的次数） |
| `ForceBuy` | priceRate | 以“总价值 × priceRate”付给原主人，所有权转给 Owner |

### 4.5 修正（只在 Before 类触发器中有意义）
| 效果 | 参数 | 说明 |
|---|---|---|
| `ModifyAmountPercent` | percent | `Amount = Amount × (100 + percent) / 100`，例如 -15、+100 |
| `ModifyAmountFlat` | delta | `Amount += delta` |
| `SetAmount` | value | `Amount = value`（例如骰子数设为 3） |
| `CancelAction` | – | `Cancelled = true` |

### 4.6 Buff 与牌堆
| 效果 | 参数 | 说明 |
|---|---|---|
| `AddBuff` | buffId, rounds | 给目标（玩家或地产）挂 Buff，持续 N 轮 |
| `DrawCard` | deck | 从牌堆抽 1 张（机会/命运格的 landRules 就是这样配置的） |

## 5. 目标 TargetSpec 与条件 ConditionDef

### 5.1 目标
| 类型 | 参数 | 来源 |
|---|---|---|
| `Self` | – | Owner |
| `Subject` | – | 上下文主体 |
| `AllOpponents` | – | 其他存活玩家 |
| `ChosenOpponent` | – | `Args.PlayerSeat`，需要玩家选择 |
| `ChosenOwnProperty` | filter（maxLevel、notMaxLevel、allowStation） | `Args.TileIndex` |
| `ChosenOpponentProperty` | filter（同上） | `Args.TileIndex` |
| `ContextTile` | – | 上下文中的格子 |
| `ChosenNumber` | min, max | `Args.Number` |

需要玩家选择的目标（Chosen*）会决定客户端进入哪种选择界面。**服务器会重新校验目标是否合法**，非法时返回 `InvalidTarget`，状态不变。

### 5.2 条件
| 条件 | 参数 | 说明 |
|---|---|---|
| `TileTypeIs` | tileType | 上下文格子的类型 |
| `TileOwnerIs` | Self / Opponent / None | 上下文格子的主人 |
| `CashAtLeast` | amount | Owner 现金 ≥ amount |
| `HasMonopolyOnTile` | – | 上下文格子所在色组被其主人垄断 |
| `IsSubjectSelf` | – | Subject == Owner（被动只对自己的事件生效时使用） |
| `RandomChance` | percent | 通过 IRandom 判定，概率触发 |

### 5.3 交租的结算顺序（示例，其他 Before 类触发器同理）
1. 由地产表计算基础租金（等级租金、车站数量、垄断 ×1.5）→ `Amount`
2. 触发 `OnBeforeCollectRent`：地产上的 Buff → 收租人身上的 Buff → 收租人被动
3. 触发 `OnBeforePayRent`：付租人身上的 Buff → 付租人被动 → 付租人的手牌·自动卡（满足条件就消耗，多张时用最早获得的那张）
4. 任一步骤 `Cancelled` → 产出 `RentWaived` 事件，结束
5. 百分比修正按上述顺序**依次相乘**，最后四舍五入到 10 → 支付（钱不够走破产流程）

每次修正都会产出一个 `EffectApplied` 事件（来源 + 效果 + 数值变化），客户端据此通用飘字，例如“合同漏洞：租金 -20%”。

---

## 6. 首版内容的配置示例

> 下面用类 JSON 表示，Excel 中是多态 bean 列（`$type` + 参数）。

```jsonc
// 栗子被动「砍价达人」
{ "trigger": "OnBeforeBuy", "conditions": [{"$type":"IsSubjectSelf"}], "target": {"$type":"Self"},
  "effects": [{"$type":"ModifyAmountPercent","percent":-20}] }

// 豆豆被动「熟门熟路」：三条规则（机会、命运各一条，因为条件之间是“且”的关系）
[{ "trigger": "OnBeforeSentToJail", "conditions": [{"$type":"IsSubjectSelf"}], "target": {"$type":"Self"},
   "effects": [{"$type":"CancelAction"}] },
 { "trigger": "OnLand", "conditions": [{"$type":"IsSubjectSelf"},{"$type":"TileTypeIs","tileType":"Chance"}],
   "target": {"$type":"Self"}, "effects": [{"$type":"GainMoney","amount":300}] },
 { "trigger": "OnLand", "conditions": [{"$type":"IsSubjectSelf"},{"$type":"TileTypeIs","tileType":"Fate"}],
   "target": {"$type":"Self"}, "effects": [{"$type":"GainMoney","amount":300}] }]

// 墨墨主动「法院禁令」：给对手挂 Buff
{ "trigger": "OnUse", "target": {"$type":"ChosenOpponent"},
  "effects": [{"$type":"AddBuff","buffId":"rent_block_player","rounds":2}] }

// Buff rent_block_player（挂在玩家身上）
{ "trigger": "OnBeforeCollectRent", "conditions": [{"$type":"IsSubjectSelf"}],
  "effects": [{"$type":"CancelAction"}] }

// 免租券（手牌·自动）
{ "trigger": "OnBeforePayRent", "conditions": [{"$type":"IsSubjectSelf"}],
  "effects": [{"$type":"CancelAction"}] }

// 奢侈税格（tiles.landRules）
{ "trigger": "OnLand", "target": {"$type":"Subject"},
  "effects": [{"$type":"PayPercentOfAssets","percent":5,"min":500}] }
```

### 6.1 首版全部内容 → 用到的效果
| 内容 | 触发器 | 目标 | 效果 |
|---|---|---|---|
| 麦麦被动 | OnPassStart | Self | ModifyAmountFlat(+500) |
| 麦麦主动 | OnUse | ChosenOwnProperty | AddBuff(rent_double_tile, 3) |
| 栗子被动 | OnBeforeBuy | Self | ModifyAmountPercent(-20) |
| 栗子主动 | OnUse | ChosenOpponentProperty(maxLevel=1, 不含车站) | ForceBuy(1.2) |
| 豆豆被动 | OnBeforeSentToJail / OnLand | Self | CancelAction / GainMoney(300) |
| 豆豆主动 | OnUse | ChosenNumber(1,6) | SetFixedDice |
| 墨墨被动 | OnBeforePayRent | Self | ModifyAmountPercent(-15) |
| 墨墨主动 | OnUse | ChosenOpponent | AddBuff(rent_block_player, 2) |
| C01 / C02 | OnDraw | Self | MoveSteps(+3 / -3) |
| C03 / C04 / F06 | OnDraw | Self | GainMoney |
| C05 | OnDraw | Self | MoveToNearest(Station) |
| C06 | OnUse | Self | AddBuff(dice_three, 0)：本回合有效的 Buff，`OnBeforeRoll` 时 SetAmount(3) |
| C07 | OnBeforePayRent（手牌自动） | Self | CancelAction |
| C08 | OnBeforeSentToJail（手牌自动） | Self | CancelAction |
| C09 | OnUse | ChosenOwnProperty(notMaxLevel) | UpgradeProperty(1, free) |
| C10 | OnDraw | Self | MoveToTile(Start) |
| F01 / F02 | OnDraw | Self | CollectFromEach / PayToEach(300) |
| F03 | OnDraw | Self | PayBank(500) |
| F04 | OnDraw | Self | PayPerBuildingLevel(100) |
| F05 | OnDraw | Self | SendToJail |
| F07 | OnUse | ChosenOpponentProperty | AddBuff(rent_block_tile, 2) |
| F08 | OnDraw | – | TransferRichestToPoorest(1000) |
| F09 | OnUse | ChosenOwnProperty | AddBuff(rent_up_tile, 2)：ModifyAmountPercent(+50) |
| F10 | OnDraw | Self | GainPerProperty(100) |
| 机会/命运格 | OnLand | Subject | DrawCard(Chance/Fate) |
| 税务格 | OnLand | Subject | PayBank(1000) / PayPercentOfAssets(5, 500) |

> 轮数为 0 的 Buff 表示“本回合有效”，在回合结束时移除。持续 N 轮的 Buff 在第 N 次 `OnRoundStart` 时移除。

---

## 7. 代码结构

```
Shared/Rules/Effects/
├─ EffectEngine.cs        Raise(trigger, ctx)：收集有效规则 → 检查条件 → 解析目标 → 依次执行效果
├─ EffectRegistry.cs      Luban 多态 bean 类型 → IEffect / ICondition / ITargetResolver 实现
├─ TriggerContext.cs
├─ Effects/*.cs           每种效果一个类：IEffect.Execute(GameState, TriggerContext, EffectDef, List<GameEvent>)
├─ Conditions/*.cs
└─ Targets/*.cs           解析目标，并校验 TargetArgs 是否合法（同时供 AI 枚举候选目标）
```

- 效果只能通过 `GameState` 的公共方法修改状态，例如 `Pay`、`Move`、`SetOwner`，并且**必须产出对应的 GameEvent**。
- 随机数只能通过 `IRandom`。
- 启动时 `EffectRegistry.Validate(tables)` 会扫描全部配表，发现未注册的效果、条件或目标类型时直接报错（同时作为单元测试）。

---

## 8. 边界：什么只改配表，什么需要写代码

### ✅ 只改配表
- 新卡牌、新技能、新 Buff、新地块事件：只要用到的是**已有**的触发器、条件、目标、效果，参数随意组合。
- 修改任何数值：价格、租金、概率、持续轮数、奖励金额。
- 新地图：格子、坐标、色组、地产、该地图专属卡牌（`mapId`）。
- 新角色：只要技能由已有的积木组成。
- AI 参数调整（ai_config）。

### 🛠 需要写代码（按固定流程：Shared 测试 → 服务器 → 客户端表现）
1. **新效果类型**，例如“与随机一名玩家交换位置”（Day 7 要验证的就是这一项）→ 新建 `IEffect` + 注册 + 测试 + 客户端 Presenter（通用飘字可以先顶上）。
2. **新触发器**，例如“当别人购买地产时” → 规则引擎中插入新的 Raise 调用点。
3. **新目标类型**，例如“选择一个空格子” → 目标解析 + 客户端新的选择交互 + AI 候选枚举。
4. **新条件类型**。
5. **改变回合流程本身**，例如增加交易阶段、拍卖。
6. **新的输入方式**，例如需要玩家在两个选项中二选一的卡。

> 原则：新增一种“积木”就要写代码；用已有“积木”拼新内容只改配表。
