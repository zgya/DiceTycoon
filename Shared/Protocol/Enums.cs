namespace DiceTycoon.Shared.Protocol
{
    /// <summary>回合阶段，见 docs/Architecture.md §2.1</summary>
    public enum Phase
    {
        TurnStart = 0,
        PreRoll = 1,
        Resolving = 2,
        AwaitBuy = 3,
        Manage = 4,
        TurnEnd = 5,
        GameOver = 6,
    }

    public enum KickReason
    {
        DuplicateLogin = 0,
        ServerShutdown = 1,
        Banned = 2,
    }

    public enum ReconnectMode
    {
        /// <summary>补发 lastSeq 之后的事件</summary>
        Delta = 0,
        /// <summary>发送脱敏后的完整快照</summary>
        Snapshot = 1,
    }

    public enum TurnSkipReason
    {
        Jailed = 0,
    }

    public enum MoveKind
    {
        /// <summary>正常逐格前进</summary>
        Walk = 0,
        /// <summary>逐格后退</summary>
        Backward = 1,
        /// <summary>直接传送（例如送往拘留所）</summary>
        Teleport = 2,
    }

    /// <summary>金钱变化原因（用于客户端飘字文案）</summary>
    public enum MoneyReason
    {
        StartReward = 0,
        Rent = 1,
        Tax = 2,
        Card = 3,
        Skill = 4,
        BuyProperty = 5,
        Upgrade = 6,
        SellBuilding = 7,
        SellLand = 8,
        ForceBuy = 9,
        Bankrupt = 10,
        Effect = 11,
    }

    public enum OwnerChangeReason
    {
        ForceBuy = 0,
        Sold = 1,
        Bankrupt = 2,
    }

    public enum CardDiscardReason
    {
        HandFull = 0,
        Used = 1,
        Bankrupt = 2,
        Instant = 3,
    }

    /// <summary>效果来源类型</summary>
    public enum EffectSourceKind
    {
        Card = 0,
        Skill = 1,
        Tile = 2,
        Buff = 3,
        System = 4,
    }

    public enum HostingReason
    {
        Timeout = 0,
        Disconnected = 1,
        Manual = 2,
        Reconnected = 3,
    }

    public enum GameOverReason
    {
        LastSurvivor = 0,
        MaxRounds = 1,
    }
}
