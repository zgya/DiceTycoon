using System;
using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules.Effects;

namespace DiceTycoon.Shared.Rules
{
    /// <summary>
    /// 规则引擎（Architecture.md §1.2）：服务器和 Simulator 的唯一入口。
    /// - Apply 会一直推进状态，直到再次需要玩家输入或对局结束；
    /// - 非法 Intent 返回错误码，不改变状态，也不产生事件；
    /// - 引擎不知道时间：超时由服务器处理（调用 AI 生成 Intent 后同样走 Apply）；
    /// - 随机数全部来自构造时注入的 IRandom，固定种子可复现。
    /// </summary>
    public sealed class GameEngine
    {
        private readonly Dictionary<int, MapInfo> _maps = new Dictionary<int, MapInfo>();

        public Tables Tables { get; }
        public IRandom Random { get; }

        public GameEngine(Tables tables, IRandom random)
        {
            Tables = tables ?? throw new ArgumentNullException(nameof(tables));
            Random = random ?? throw new ArgumentNullException(nameof(random));
        }

        public MapInfo GetMap(int mapId)
        {
            if (!_maps.TryGetValue(mapId, out var map)) _maps[mapId] = map = MapInfo.Build(Tables, mapId);
            return map;
        }

        /// <summary>为指定状态创建执行上下文（AI、模拟器可用它读取经济数据）；事件写入新的列表</summary>
        public GameContext CreateContext(GameState state) => new GameContext(Tables, Random, state, GetMap(state.MapId), new List<GameEvent>());

        // ==================== 开局 ====================

        /// <summary>创建对局：座位、角色、牌堆（洗牌），并推进到 1 号座位的掷骰前阶段</summary>
        public StepResult Start(GameSetup setup)
        {
            if (setup == null) throw new ArgumentNullException(nameof(setup));
            if (setup.Seats == null || setup.Seats.Count < 2) throw new ArgumentException("至少需要 2 个座位");
            var map = GetMap(setup.MapId);
            var c = Tables.TbConstant;

            var state = new GameState { GameId = setup.GameId, MapId = setup.MapId, Phase = Phase.TurnStart };
            var players = new List<GamePlayerInfo>();
            for (var i = 0; i < setup.Seats.Count; i++)
            {
                var seat = setup.Seats[i];
                if (seat.CharacterId != 0 && Tables.TbCharacter.GetOrDefault(seat.CharacterId) == null)
                    throw new ArgumentException($"角色 {seat.CharacterId} 不存在");
                state.Players.Add(new PlayerState
                {
                    Seat = i, PlayerId = seat.PlayerId, Nickname = seat.Nickname, IsAI = seat.IsAI, CharacterId = seat.CharacterId,
                    Cash = c.InitialCash, Position = map.StartIndex, Online = true,
                });
                players.Add(new GamePlayerInfo { Seat = i, PlayerId = seat.PlayerId, Nickname = seat.Nickname, IsAI = seat.IsAI, CharacterId = seat.CharacterId });
            }
            foreach (var t in map.PropertyTiles)
                state.Properties.Add(new PropertyState { TileIndex = t, PropertyId = map.PropertyByTile[t].Id });

            var result = new StepResult { State = state };
            var gc = new GameContext(Tables, Random, state, map, result.Events);

            // 牌堆：通用卡（mapId = 0）+ 本地图专属卡，按 copies 复制后洗牌
            foreach (var card in Tables.TbCard.DataList)
            {
                if (card.MapId != 0 && card.MapId != setup.MapId) continue;
                for (var k = 0; k < Math.Max(1, card.Copies); k++) state.Deck(card.Deck).DrawPile.Add(card.Id);
            }
            gc.Shuffle(state.ChanceDeck.DrawPile);
            gc.Shuffle(state.FateDeck.DrawPile);

            gc.Emit(new GameStartedEvent
            {
                GameId = setup.GameId, MapId = setup.MapId, Players = players, InitialCash = c.InitialCash,
                ChanceDeckCount = state.ChanceDeck.DrawPile.Count, FateDeckCount = state.FateDeck.DrawPile.Count,
            });
            TurnFlow.BeginGame(gc);
            return result;
        }

        // ==================== 玩家意图 ====================

        public StepResult Apply(GameState state, int seat, Intent intent)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (intent == null) return StepResult.Fail(ErrorCode.InvalidIntent);
            if (!state.IsValidSeat(seat)) return StepResult.Fail(ErrorCode.NotInGame);

            var result = new StepResult();
            var gc = new GameContext(Tables, Random, state, GetMap(state.MapId), result.Events);

            if (intent is CancelHostingIntent)
            {
                var p = state.Players[seat];
                if (p.Hosted)
                {
                    p.Hosted = false;
                    gc.Emit(new HostingChangedEvent { Seat = seat, Hosted = false, Reason = HostingReason.Manual });
                }
                return result;
            }

            if (state.Phase == Phase.GameOver) return StepResult.Fail(ErrorCode.InvalidPhase);
            if (state.Players[seat].Bankrupt) return StepResult.Fail(ErrorCode.NotInGame);
            if (seat != state.CurrentSeat || state.Pending == null || state.Pending.Seat != seat) return StepResult.Fail(ErrorCode.NotYourTurn);

            ErrorCode err;
            switch (intent)
            {
                case RollDiceIntent _: err = RollDice(gc); break;
                case BuyPropertyIntent buy: err = Buy(gc, buy.TileIndex); break;
                case SkipBuyIntent _: err = SkipBuy(gc); break;
                case UpgradeIntent up: err = Upgrade(gc, up.TileIndex); break;
                case EndTurnIntent _: err = EndTurn(gc); break;
                case UseCardIntent use: err = UseCard(gc, use); break;
                case UseSkillIntent skill: err = UseSkill(gc, skill); break;
                default: err = ErrorCode.InvalidIntent; break;
            }
            if (err != ErrorCode.Ok)
            {
                // 所有处理函数都先校验再修改，校验失败时还没有产生任何事件
                return StepResult.Fail(err);
            }
            return result;
        }

        private static ErrorCode RollDice(GameContext gc)
        {
            var s = gc.State;
            if (s.Phase != Phase.PreRoll) return ErrorCode.InvalidPhase;
            var seat = s.CurrentSeat;

            s.Phase = Phase.Resolving;
            s.Pending = null;
            s.Turn.Rolled = true;

            int[] values;
            var isFixed = false;
            if (s.Turn.FixedDie.HasValue)
            {
                values = new[] { s.Turn.FixedDie.Value };
                isFixed = true;
            }
            else
            {
                var ctx = new TriggerContext
                {
                    Trigger = TriggerType.OnBeforeRoll,
                    Subject = seat,
                    Amount = s.Turn.DiceCount ?? gc.Const.DiceCount,
                };
                EffectEngine.Raise(gc, ctx);
                var count = Math.Max(1, (int)Math.Round(ctx.Amount));
                values = new int[count];
                for (var i = 0; i < count; i++) values[i] = gc.Random.Next(1, gc.Const.DiceFaces + 1);
            }

            var total = 0;
            foreach (var v in values) total += v;
            gc.Emit(new DiceRolledEvent { Seat = seat, Values = values, Total = total, Fixed = isFixed });
            gc.MoveSteps(seat, total);
            TurnFlow.AfterResolve(gc);
            return ErrorCode.Ok;
        }

        private static ErrorCode Buy(GameContext gc, int tileIndex)
        {
            var s = gc.State;
            if (s.Phase != Phase.AwaitBuy) return ErrorCode.InvalidPhase;
            if (s.Turn.PendingBuyTile != tileIndex) return ErrorCode.WrongTile;
            var seat = s.CurrentSeat;
            var p = gc.Player(seat);
            if (p.Cash < Economy.BuyPrice(gc, seat, tileIndex, dryRun: true)) return ErrorCode.NotEnoughCash;

            var price = Economy.BuyPrice(gc, seat, tileIndex, dryRun: false);
            gc.Emit(new PropertyBoughtEvent { Seat = seat, TileIndex = tileIndex, Price = price });
            p.Cash -= price;
            gc.Emit(new MoneyChangedEvent { Seat = seat, Delta = -price, Cash = p.Cash, Reason = MoneyReason.BuyProperty });
            gc.SetOwner(tileIndex, seat, null, price);
            TurnFlow.ManageOrEnd(gc);
            return ErrorCode.Ok;
        }

        private static ErrorCode SkipBuy(GameContext gc)
        {
            if (gc.State.Phase != Phase.AwaitBuy) return ErrorCode.InvalidPhase;
            TurnFlow.ManageOrEnd(gc);
            return ErrorCode.Ok;
        }

        private static ErrorCode Upgrade(GameContext gc, int tileIndex)
        {
            var s = gc.State;
            if (s.Phase != Phase.Manage) return ErrorCode.InvalidPhase;
            var seat = s.CurrentSeat;
            var prop = s.PropertyAt(tileIndex);
            if (prop == null || prop.OwnerSeat != seat) return ErrorCode.NotOwner;
            var def = gc.PropertyDef(tileIndex);
            if (def.Kind != PropertyKind.Land || prop.Level >= Economy.MaxLevel(gc, def)) return ErrorCode.CannotUpgrade;
            if (s.Turn.UpgradedTiles.Contains(tileIndex)) return ErrorCode.AlreadyUpgradedThisTurn;
            var p = gc.Player(seat);
            if (p.Cash < def.UpgradeCost) return ErrorCode.NotEnoughCash;

            p.Cash -= def.UpgradeCost;
            prop.Level++;
            s.Turn.UpgradedTiles.Add(tileIndex);
            gc.Emit(new PropertyUpgradedEvent { Seat = seat, TileIndex = tileIndex, Level = prop.Level, Cost = def.UpgradeCost });
            gc.Emit(new MoneyChangedEvent { Seat = seat, Delta = -def.UpgradeCost, Cash = p.Cash, Reason = MoneyReason.Upgrade });
            TurnFlow.ManageOrEnd(gc);
            return ErrorCode.Ok;
        }

        private static ErrorCode EndTurn(GameContext gc)
        {
            if (gc.State.Phase != Phase.Manage) return ErrorCode.InvalidPhase;
            TurnFlow.FinishTurn(gc);
            return ErrorCode.Ok;
        }

        private static ErrorCode UseCard(GameContext gc, UseCardIntent intent)
        {
            var s = gc.State;
            if (s.Phase != Phase.PreRoll) return ErrorCode.InvalidPhase;
            var seat = s.CurrentSeat;
            var def = CardUse.Usable(gc, seat, intent.CardInstanceId, out var inst);
            if (def == null) return ErrorCode.CardNotUsable;
            var args = intent.Args ?? new TargetArgs();
            var err = EffectEngine.ValidateUse(gc, seat, def.Target, def.Rules, args);
            if (err != ErrorCode.Ok) return err;

            var p = gc.Player(seat);
            p.Hand.Remove(inst);
            gc.Emit(new CardUsedEvent { Seat = seat, CardId = inst.CardId, InstanceId = inst.InstanceId, Args = args, Auto = false });
            var ctx = new TriggerContext { Trigger = TriggerType.OnUse, Subject = seat, Args = args };
            EffectEngine.ExecuteRules(gc, ctx, EffectSourceKind.Card, inst.CardId, seat, def.Rules);
            s.Deck(def.Deck).DiscardPile.Add(inst.CardId);
            gc.Emit(new CardDiscardedEvent { Seat = seat, CardId = inst.CardId, Reason = CardDiscardReason.Used, HandCount = p.Hand.Count });
            BackToPreRoll(gc);
            return ErrorCode.Ok;
        }

        private static ErrorCode UseSkill(GameContext gc, UseSkillIntent intent)
        {
            var s = gc.State;
            if (s.Phase != Phase.PreRoll) return ErrorCode.InvalidPhase;
            var seat = s.CurrentSeat;
            var skill = SkillUse.ActiveSkill(gc, seat);
            if (skill == null || skill.Id != intent.SkillId) return ErrorCode.InvalidIntent;
            if (!SkillUse.HasUsesLeft(gc, seat, skill)) return ErrorCode.SkillAlreadyUsed;
            var args = intent.Args ?? new TargetArgs();
            var err = EffectEngine.ValidateUse(gc, seat, skill.Target, skill.Rules, args);
            if (err != ErrorCode.Ok) return err;

            gc.Player(seat).ActiveSkillUses++;
            gc.Emit(new SkillUsedEvent { Seat = seat, SkillId = skill.Id, Args = args });
            var ctx = new TriggerContext { Trigger = TriggerType.OnUse, Subject = seat, Args = args };
            EffectEngine.ExecuteRules(gc, ctx, EffectSourceKind.Skill, skill.Id, seat, skill.Rules);
            BackToPreRoll(gc);
            return ErrorCode.Ok;
        }

        /// <summary>用完卡/技能后回到掷骰前阶段（使用者破产或对局结束时除外）</summary>
        private static void BackToPreRoll(GameContext gc)
        {
            if (gc.IsOver) return;
            if (gc.Player(gc.State.CurrentSeat).Bankrupt)
            {
                TurnFlow.FinishTurn(gc);
                return;
            }
            TurnFlow.Await(gc, Phase.PreRoll);
        }

        // ==================== 系统输入 ====================

        public StepResult ApplySystem(GameState state, SystemInput input)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            var result = new StepResult();
            var gc = new GameContext(Tables, Random, state, GetMap(state.MapId), result.Events);
            switch (input)
            {
                case SetHostingInput h:
                    if (!state.IsValidSeat(h.Seat)) return StepResult.Fail(ErrorCode.NotInGame);
                    if (state.Players[h.Seat].Hosted == h.Hosted) return result;
                    state.Players[h.Seat].Hosted = h.Hosted;
                    gc.Emit(new HostingChangedEvent { Seat = h.Seat, Hosted = h.Hosted, Reason = h.Reason });
                    return result;
                case SetOnlineInput o:
                    if (!state.IsValidSeat(o.Seat)) return StepResult.Fail(ErrorCode.NotInGame);
                    if (state.Players[o.Seat].Online == o.Online) return result;
                    state.Players[o.Seat].Online = o.Online;
                    gc.Emit(new ConnectionChangedEvent { Seat = o.Seat, Online = o.Online });
                    return result;
                default:
                    return StepResult.Fail(ErrorCode.InvalidIntent);
            }
        }

        // ==================== 查询（UI / AI / 测试） ====================

        /// <summary>手牌·主动卡的全部合法目标参数；不可用时返回空列表</summary>
        public List<TargetArgs> GetCardTargets(GameState state, int seat, int cardInstanceId)
            => CardUse.Targets(CreateContext(state), seat, cardInstanceId);

        /// <summary>主动技能的全部合法目标参数；不可用（没有角色、已用完、没有合法目标）时返回空列表</summary>
        public List<TargetArgs> GetSkillTargets(GameState state, int seat)
            => SkillUse.Targets(CreateContext(state), seat);

        public int GetTotalAssets(GameState state, int seat) => Economy.TotalAssets(CreateContext(state), seat);
    }
}
