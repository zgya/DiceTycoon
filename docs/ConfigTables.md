# Luban 配表设计（ConfigTables）

> 客户端和服务器共用同一份配表。Excel 放在 `Tables/Datas/`，`gen.bat` 生成代码到 `Shared/Config`、数据到 `Shared/Data`。**生成的代码禁止手改。**
> 数值来自 GDD.md；效果相关字段的含义见 EffectSystem.md。

---

## 1. 表一览

| 表 | 模式 | 主键 | 说明 |
|---|---|---|---|
| `TbConstant` | one（单行） | – | 全局常量 |
| `TbMap` | map | `id` | 地图 |
| `TbTile` | map | `id` | 格子（按地图区分） |
| `TbColorGroup` | map | `id` | 色组 |
| `TbProperty` | map | `id` | 地产和车站 |
| `TbCard` | map | `id` | 机会卡 / 命运卡 |
| `TbCharacter` | map | `id` | 角色 |
| `TbSkill` | map | `id` | 技能（被动 + 主动） |
| `TbBuff` | map | `id` | Buff |
| `TbAiConfig` | one | – | 唯一一套 AI 的决策参数 |
| `TbAiName` | list | – | 补位 AI 的随机昵称 |
| `TbSound` | map | `id` | 触发键 → 音效 / BGM（只有客户端用） |

> 在计划要求的 8 张表之外增加了 `TbColorGroup`、`TbBuff`、`TbAiName`：色组和 Buff 被多处引用，单独成表更方便扩展。

### 1.1 引用关系
```mermaid
erDiagram
    TbMap ||--o{ TbTile : "mapId"
    TbMap ||--o{ TbColorGroup : "mapId"
    TbTile }o--o| TbProperty : "propertyId"
    TbProperty }o--o| TbColorGroup : "colorGroupId"
    TbCard }o--o| TbMap : "mapId（0=通用）"
    TbCharacter ||--|| TbSkill : "passiveSkillId"
    TbCharacter ||--|| TbSkill : "activeSkillId"
    TbSkill }o--o{ TbBuff : "AddBuff.buffId"
    TbCard }o--o{ TbBuff : "AddBuff.buffId"
```
Luban 的 `ref` 校验保证所有引用都存在，生成时就能发现填错的 ID。

---

## 2. 枚举（`__enums__.xlsx`）

| 枚举 | 值 |
|---|---|
| `TileType` | Start, Property, Station, Chance, Fate, Tax, Jail, GoToJail, Rest |
| `PropertyKind` | Land, Station |
| `DeckType` | Chance, Fate |
| `CardUseMode` | Instant, HandActive, HandAuto |
| `SkillKind` | Passive, Active |
| `TriggerType` | OnUse, OnDraw, OnLand, OnTurnStart, OnRoundStart, OnBeforeRoll, OnPassStart, OnBeforeBuy, OnBeforeCollectRent, OnBeforePayRent, OnBeforeSentToJail |
| `OwnerFilter` | Self, Opponent, None |
| `BuffAttach` | Player, Property |
| `BuffStack` | Refresh, Stack, Ignore |

## 3. Bean（`__beans__.xlsx`）

```
EffectRule      { trigger: TriggerType; conditions: list<ConditionDef>; target: TargetSpec; effects: list<EffectDef> }

TargetSpec（多态）: Self | Subject | AllOpponents | ChosenOpponent
                  | ChosenOwnProperty{maxLevel:int=-1, notMaxLevel:bool, allowStation:bool}
                  | ChosenOpponentProperty{同上} | ContextTile | ChosenNumber{min:int, max:int}

ConditionDef（多态）: TileTypeIs{tileType} | TileOwnerIs{owner:OwnerFilter} | CashAtLeast{amount}
                    | HasMonopolyOnTile | IsSubjectSelf | RandomChance{percent}

EffectDef（多态）: GainMoney{amount} | PayBank{amount} | PayPercentOfAssets{percent, min}
                 | CollectFromEach{amount} | PayToEach{amount} | PayPerBuildingLevel{perLevel}
                 | GainPerProperty{perProperty} | TransferRichestToPoorest{amount}
                 | MoveSteps{steps} | MoveToNearest{tileType} | MoveToTile{tileType, index:int=-1} | SendToJail
                 | SetDiceCount{count} | SetFixedDice
                 | UpgradeProperty{levels, free:bool} | ForceBuy{priceRate:float}
                 | ModifyAmountPercent{percent} | ModifyAmountFlat{delta} | SetAmount{value} | CancelAction
                 | AddBuff{buffId:string#ref=TbBuff, rounds} | DrawCard{deck:DeckType}
```
schema 实际定义在 `Tables/Defines/*.xml`（enums.xml、effects.xml、tables.xml）。

**Excel 单元格填写格式**（已用 Luban v5.2.0 验证）：
- 一条规则：`触发器;目标;效果1|效果2;条件1|条件2`；没有条件时省略最后一段（条件必须放在最后，因为空段会被忽略）
- 多条规则：用 `/` 分隔
- 多态 bean：`类型名,参数1,参数2`

| 示例 | 含义 |
|---|---|
| `OnDraw;Self;GainMoney,800` | 抽到时获得 800 |
| `OnBeforeBuy;Self;ModifyAmountPercent,-15;IsSubjectSelf` | 自己购买时价格 -15% |
| `OnUse;ChosenOwnProperty,-1,true,false;UpgradeProperty,1,true` | 选自己一块未满级的普通地产，免费升 1 级 |
| `OnBeforeSentToJail;Self;CancelAction;IsSubjectSelf/OnLand;Self;GainMoney,300;IsSubjectSelf\|TileTypeIs,Chance` | 两条规则 |

---

## 4. 各表字段

### 4.1 TbConstant（单行）
| 字段 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| `initialCash` | int | 20000 | 初始资金 |
| `passStartReward` | int | 2000 | 起点奖励 |
| `maxRounds` | int | 30 | 最大轮数 |
| `playerCount` | int | 3 | 每局人数 |
| `diceCount` | int | 2 | 默认骰子数 |
| `diceFaces` | int | 6 | 骰子面数 |
| `jailSkipTurns` | int | 1 | 拘留跳过回合数 |
| `handLimit` | int | 3 | 手牌上限 |
| `monopolyRentRate` | float | 1.5 | 垄断租金倍率 |
| `sellBuildingRefundRate` | float | 0.5 | 拆建筑退款比例 |
| `sellLandRefundRate` | float | 0.5 | 卖地退款比例 |
| `maxLevel` | int | 4 | 最高建筑等级 |
| `moneyRounding` | int | 10 | 金额取整单位 |
| `turnTimeoutSec` | int | 15 | 每步超时 |
| `timeoutsToHost` | int | 2 | 连续超时几次进入托管 |
| `matchFillTimeoutSec` | int | 30 | 匹配补位等待时间 |
| `charSelectSec` | int | 10 | 选角时长 |
| `reconnectHoldSec` | int | 120 | 掉线保留席位 |
| `heartbeatTimeoutSec` | int | 30 | 心跳超时 |
| `maxMsgPerSec` | int | 5 | 限流 |
| `deltaReplayMaxEvents` | int | 50 | 重连时补发事件的上限，超过则发快照 |
| `animBudgetMs` | map<string,int> | DiceRolled:1200, MoveStep:250, CardDrawn:1500, RentPaid:1000, … | 事件表现时长估算（服务器用于计算 deadline） |
| `animBudgetCapMs` | int | 8000 | 单批事件表现预算上限 |

### 4.2 TbMap
| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | int | 1 = 雪绒镇，2 = 雪糕港（Day 7） |
| `name` | string | 地图名 |
| `desc` | string | 大厅介绍 |
| `tileCount` | int | 32；与 TbTile 中该地图的格子数一致（加载时校验） |
| `startIndex` | int | 起点格编号 |
| `jailIndex` | int | 拘留所格编号 |
| `boardArt` / `thumbArt` | string | 资源名（通过 AssetService 加载） |
| `bgm` | string | 对局 BGM 资源名 |
| `enabled` | bool | 是否出现在大厅 |
| `sortOrder` | int | 大厅排序 |

### 4.3 TbTile
| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | int | `mapId × 1000 + index`，例如 1004 |
| `mapId` | int#ref=TbMap | |
| `index` | int | 0..tileCount-1，前进方向递增 |
| `type` | TileType | |
| `name` | string | 显示名（地产格可留空，使用 TbProperty.name） |
| `propertyId` | int?#ref=TbProperty | 地产/车站格才填 |
| `gridX` / `gridY` | float | 棋盘坐标（客户端按此摆放格子，**不同形状的地图只改这里**） |
| `landRules` | list<EffectRule> | 落地规则，例如税务、抽卡 |
| `art` | string | 地块图资源名 |

### 4.4 TbColorGroup
| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | int | `mapId × 100 + 序号`，例如 101 = 雪绒镇 G1 |
| `mapId` | int#ref=TbMap | |
| `name` | string | 面包坊、花市…… |
| `color` | string | 十六进制颜色，例如 `#A0522D` |
| `monopolyRentRate` | float? | 留空时使用 TbConstant.monopolyRentRate |

### 4.5 TbProperty
| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | int | `mapId × 1000 + index`（与格子 ID 一致，方便查找） |
| `mapId` | int#ref=TbMap | |
| `name` | string | 姜饼巷…… |
| `kind` | PropertyKind | Land / Station |
| `colorGroupId` | int?#ref=TbColorGroup | 车站留空 |
| `price` | int | 地价 |
| `upgradeCost` | int | 每级升级费（车站填 0） |
| `rents` | list<int> | Land：5 个值（空地、1–4 级）；Station：4 个值（拥有 1–4 个车站） |
| `desc` | string | 详情页一句话介绍 |
| `art` | string | 资源名 |

### 4.6 TbCard
| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | string | C01…C10、F01…F10 |
| `mapId` | int | 0 = 所有地图通用 |
| `deck` | DeckType | |
| `name` | string | |
| `text` | string | 幽默文案 |
| `effectText` | string | 效果说明（UI 显示） |
| `useMode` | CardUseMode | |
| `copies` | int | 牌堆中的张数，默认 1 |
| `target` | TargetSpec | 手牌·主动卡选择目标的方式（客户端据此进入选择模式） |
| `rules` | list<EffectRule> | |
| `aiUsePriority` | int | AI 使用倾向，0 = 从不主动用 |
| `art` | string | 卡面插图资源名 |

### 4.7 TbCharacter
| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | int | 1 麦麦、2 栗子、3 豆豆、4 墨墨 |
| `name` / `title` | string | 名字 / 称号（“小熊面包师”） |
| `desc` | string | 选角界面简介 |
| `passiveSkillId` | string#ref=TbSkill | |
| `activeSkillId` | string#ref=TbSkill | |
| `portraitArt` / `pawnArt` / `avatarArt` | string | 立绘 / 棋子 / 头像资源名前缀（表情用后缀区分） |
| `enabled` | bool | |

### 4.8 TbSkill
| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | string | 例如 `maimai_passive`、`maimai_active` |
| `name` / `desc` | string | |
| `kind` | SkillKind | |
| `usesPerGame` | int | 主动技能 = 1；被动 = 0（不限） |
| `target` | TargetSpec | 主动技能选择目标的方式 |
| `rules` | list<EffectRule> | |
| `icon` | string | |

### 4.9 TbBuff
| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | string | `rent_double_tile`、`rent_up_tile`、`rent_block_tile`、`rent_block_player`、`dice_three` |
| `name` / `desc` | string | 鼠标悬停 / 点击时的说明 |
| `attach` | BuffAttach | 挂在玩家还是地产上 |
| `stack` | BuffStack | 重复添加时：刷新时长 / 叠加 / 忽略 |
| `rules` | list<EffectRule> | Buff 生效期间的规则 |
| `icon` | string | |

### 4.10 TbAiConfig（单行，唯一一套 AI）
| 字段 | 类型 | 初始值 | 说明 |
|---|---|---|---|
| `safeCashMin` | int | 2000 | 无论如何至少保留的现金 |
| `safeCashRentRatio` | float | 0.8 | 安全线 = max(safeCashMin, 场上对手最高租金 × 该比例) |
| `buyBaseScore` | int | 50 | 购买基础意愿 |
| `buyCompleteMonopolyBonus` | int | 60 | 买下后能凑齐色组 |
| `buyBlockMonopolyBonus` | int | 40 | 买下能阻止对手凑齐色组 |
| `buyStationBonus` | int | 15 | 车站加分 |
| `buyScoreThreshold` | int | 50 | 分数 ≥ 阈值且买后现金 ≥ 安全线才买；凑齐色组时允许突破安全线到 safeCashMin |
| `upgradeMonopolyFirst` | bool | true | 整理阶段优先升级垄断色组 |
| `upgradeMaxPerTurn` | int | 3 | 每回合最多升级几块（避免现金掏空） |
| `skillUseMinRound` | int | 5 | 第几轮之后才考虑用主动技能（最后 3 轮必用） |
| `forceBuyMaxCashRatio` | float | 0.5 | 闪电签约花费不超过现金的比例 |
| `rentBlockMinRent` | int | 1500 | 对手最高租金 ≥ 该值时使用法院禁令 / 修路围挡 |
| `thinkDelayMinMs` / `thinkDelayMaxMs` | int | 1000 / 2000 | 托管和 AI 玩家每步的随机延迟（服务器使用） |

### 4.11 TbAiName
| 字段 | 类型 | 说明 |
|---|---|---|
| `name` | string | 补位 AI 的随机昵称，例如“晒太阳的猫”“早起的面包”等，30 个以上 |

### 4.12 TbSound（sound.xlsx，只有客户端用）
| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | string | 触发键：事件类名（`DiceRolledEvent`，事件开始播放时自动触发）、`事件类名.场合`（`PlayerMovedEvent.Hop`、`TurnStartedEvent.Mine`、`MonopolyChangedEvent.Gained`、`PlayerMovedEvent.Teleport`）、`Ui.Tap` / `Ui.Tick` / `Ui.Error`、`Bgm.Lobby` / `Bgm.Game` / `Bgm.Win` / `Bgm.Lose` |
| `clips` | (list#sep=,),string | 资源名（`sfx_*` / `bgm_*`），多个时随机挑一个 |
| `volume` | float | 0–1，再乘玩家设置的音量 |
| `pitchJitter` | float | 音高随机浮动，0.05 = ±5%（只用于音效） |
| `minIntervalMs` | int | 同一触发键两次播放的最短间隔（防止跳格、滴答叠成一片） |
| `desc` | string | 说明 |

表里没有的触发键不出声。对局 BGM 优先用 `TbMap.bgm`，没填时用 `Bgm.Game`。

---

## 5. 雪绒镇数据摘要（填表依据）

| 表 | 行数 | 内容来源 |
|---|---|---|
| TbMap | 1 | 雪绒镇 |
| TbTile | 32 | GDD §2 |
| TbColorGroup | 8 | G1–G8，颜色：栗棕 `#A0522D`、天蓝 `#6EC6F0`、粉 `#F49AC1`、橙 `#F5A04A`、红 `#E8505B`、黄 `#F2C94C`、绿 `#6FCF7F`、深蓝 `#3D5A98` |
| TbProperty | 22 | 18 块地产 + 4 个车站，GDD §4.2 和 §4.4 |
| TbCard | 20 | GDD §8 |
| TbCharacter | 4 | GDD §7 |
| TbSkill | 8 | 4 被动 + 4 主动 |
| TbBuff | 5 | EffectSystem.md §6.1 |
| TbAiName | 30+ | |

## 6. 加载时校验（写进单元测试）
1. 每张地图的格子编号连续、数量等于 `tileCount`，恰好有 1 个起点和 1 个拘留所。
2. 地产格必须填 `propertyId`，并且地产的 `mapId` 与格子一致。
3. Land 的 `rents` 长度 = maxLevel + 1，Station 的长度 = 该地图的车站数。
4. 每个色组至少有 2 块地产。
5. 所有 EffectRule 中的类型都已在 EffectRegistry 中注册。
6. 角色的 passive/active 技能 `kind` 正确；主动技能 `usesPerGame ≥ 1`。
