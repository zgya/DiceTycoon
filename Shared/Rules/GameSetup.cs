using System.Collections.Generic;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Shared.Rules
{
    /// <summary>开局参数：由服务器在选角结束后填写</summary>
    public sealed class GameSetup
    {
        public string GameId { get; set; }
        public int MapId { get; set; }
        /// <summary>按座位顺序</summary>
        public List<SeatSetup> Seats { get; set; } = new List<SeatSetup>();
    }

    public sealed class SeatSetup
    {
        public string PlayerId { get; set; }
        public string Nickname { get; set; }
        public bool IsAI { get; set; }
        public int CharacterId { get; set; }
    }

    /// <summary>引擎一步的结果。Error 不为 Ok 时 Events 为空，状态没有改变</summary>
    public sealed class StepResult
    {
        public ErrorCode Error { get; set; }
        public List<GameEvent> Events { get; set; } = new List<GameEvent>();
        /// <summary>只有 Start 会填写</summary>
        public GameState State { get; set; }

        public bool IsOk => Error == ErrorCode.Ok;

        public static StepResult Fail(ErrorCode error) => new StepResult { Error = error };
    }

    /// <summary>服务器产生的系统输入（不是玩家意图）</summary>
    public abstract class SystemInput
    {
    }

    /// <summary>托管状态变化（超时、掉线、重连）</summary>
    public sealed class SetHostingInput : SystemInput
    {
        public int Seat { get; set; }
        public bool Hosted { get; set; }
        public HostingReason Reason { get; set; }
    }

    /// <summary>连接状态变化</summary>
    public sealed class SetOnlineInput : SystemInput
    {
        public int Seat { get; set; }
        public bool Online { get; set; }
    }
}
