using System.Collections.Generic;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Shared.Client
{
    /// <summary>一名玩家的本局数据（结算页展示）</summary>
    public sealed class PlayerStats
    {
        public int Seat;
        /// <summary>付出的租金</summary>
        public int RentPaid;
        /// <summary>收到的租金</summary>
        public int RentReceived;
        /// <summary>被免掉的租金次数（免租券、封路等）</summary>
        public int RentWaived;
        public int PropertiesBought;
        public int Upgrades;
        public int CardsDrawn;
        public int CardsUsed;
        public int SkillsUsed;
        public int PassedStart;
        public int TimesJailed;
        /// <summary>现金峰值</summary>
        public int MaxCash;
    }

    /// <summary>
    /// 本局数据统计：只按收到的事件累加（不运行规则）。
    /// 断线后用快照恢复时，之前的事件拿不到，Partial 置为 true，结算页提示“数据不完整”。
    /// </summary>
    public sealed class GameStats
    {
        private readonly List<PlayerStats> _players = new List<PlayerStats>();

        /// <summary>是否漏掉了部分事件（中途用快照恢复过）</summary>
        public bool Partial { get; private set; }
        public int Rounds { get; private set; }
        public IReadOnlyList<PlayerStats> Players => _players;

        public PlayerStats Of(int seat)
        {
            while (_players.Count <= seat) _players.Add(new PlayerStats { Seat = _players.Count });
            return _players[seat];
        }

        public void Reset()
        {
            _players.Clear();
            Partial = false;
            Rounds = 0;
        }

        /// <summary>从快照恢复：之前的统计不可信，只保留并标记为不完整</summary>
        public void MarkPartial(GameSnapshot snap)
        {
            Partial = true;
            if (snap == null) return;
            Rounds = snap.Round;
            foreach (var p in snap.Players)
            {
                var s = Of(p.Seat);
                if (p.Cash > s.MaxCash) s.MaxCash = p.Cash;
            }
        }

        public void ApplyAll(IEnumerable<GameEvent> events)
        {
            foreach (var e in events) Apply(e);
        }

        public void Apply(GameEvent e)
        {
            switch (e)
            {
                case GameStartedEvent started:
                    Reset();
                    foreach (var p in started.Players) Of(p.Seat).MaxCash = started.InitialCash;
                    break;
                case RoundStartedEvent r:
                    Rounds = r.Round;
                    break;
                case GameOverEvent over:
                    if (over.TotalRounds > 0) Rounds = over.TotalRounds;
                    break;
                case RentPaidEvent rent:
                    Of(rent.FromSeat).RentPaid += rent.Amount;
                    Of(rent.ToSeat).RentReceived += rent.Amount;
                    break;
                case RentWaivedEvent waived:
                    Of(waived.FromSeat).RentWaived++;
                    break;
                case PropertyBoughtEvent bought:
                    Of(bought.Seat).PropertiesBought++;
                    break;
                case PropertyUpgradedEvent up:
                    Of(up.Seat).Upgrades++;
                    break;
                case CardDrawnEvent drawn:
                    Of(drawn.Seat).CardsDrawn++;
                    break;
                case CardUsedEvent used:
                    Of(used.Seat).CardsUsed++;
                    break;
                case SkillUsedEvent skill:
                    Of(skill.Seat).SkillsUsed++;
                    break;
                case PassedStartEvent pass:
                    Of(pass.Seat).PassedStart++;
                    break;
                case SentToJailEvent jail:
                    Of(jail.Seat).TimesJailed++;
                    break;
                case MoneyChangedEvent money:
                {
                    var s = Of(money.Seat);
                    if (money.Cash > s.MaxCash) s.MaxCash = money.Cash;
                    break;
                }
            }
        }
    }
}
