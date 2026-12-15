using System;
using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Shared.Rules
{
    /// <summary>
    /// 带回放记录的对局：包装 GameEngine，只记录成功（产生了状态变化）的输入。
    /// 非法输入不改变状态、不消耗随机数，所以不需要记录。
    /// </summary>
    public sealed class RecordingGame
    {
        public GameEngine Engine { get; }
        public GameState State { get; private set; }
        public GameReplay Replay { get; }

        public RecordingGame(Tables tables, ulong seed)
        {
            Engine = new GameEngine(tables, new SeededRandom(seed));
            Replay = new GameReplay { Seed = seed };
        }

        public StepResult Start(GameSetup setup)
        {
            var r = Engine.Start(setup);
            State = r.State;
            Replay.GameId = setup.GameId;
            Replay.MapId = setup.MapId;
            for (var i = 0; i < setup.Seats.Count; i++)
            {
                var s = setup.Seats[i];
                Replay.Players.Add(new GamePlayerInfo { Seat = i, PlayerId = s.PlayerId, Nickname = s.Nickname, IsAI = s.IsAI, CharacterId = s.CharacterId });
            }
            return r;
        }

        public StepResult Apply(int seat, Intent intent)
        {
            var r = Engine.Apply(State, seat, intent);
            if (r.IsOk && r.Events.Count > 0) Replay.Steps.Add(new ReplayStep { Kind = ReplayStepKind.Intent, Seat = seat, Intent = intent });
            return r;
        }

        public StepResult ApplySystem(SystemInput input)
        {
            var r = Engine.ApplySystem(State, input);
            if (!r.IsOk || r.Events.Count == 0) return r;
            switch (input)
            {
                case SetHostingInput h:
                    Replay.Steps.Add(new ReplayStep { Kind = ReplayStepKind.Hosting, Seat = h.Seat, Flag = h.Hosted, Reason = h.Reason });
                    break;
                case SetOnlineInput o:
                    Replay.Steps.Add(new ReplayStep { Kind = ReplayStepKind.Online, Seat = o.Seat, Flag = o.Online });
                    break;
            }
            return r;
        }
    }

    /// <summary>重放一局：返回全部事件和最终状态；任何一步失败都说明回放与规则不一致，抛出异常</summary>
    public static class ReplayRunner
    {
        public static StepResult Run(Tables tables, GameReplay replay)
        {
            if (replay == null) throw new ArgumentNullException(nameof(replay));
            var engine = new GameEngine(tables, new SeededRandom(replay.Seed));
            var setup = new GameSetup { GameId = replay.GameId, MapId = replay.MapId };
            foreach (var p in replay.Players)
                setup.Seats.Add(new SeatSetup { PlayerId = p.PlayerId, Nickname = p.Nickname, IsAI = p.IsAI, CharacterId = p.CharacterId });

            var start = engine.Start(setup);
            var result = new StepResult { State = start.State };
            result.Events.AddRange(start.Events);
            for (var i = 0; i < replay.Steps.Count; i++)
            {
                var step = replay.Steps[i];
                StepResult r;
                switch (step.Kind)
                {
                    case ReplayStepKind.Intent:
                        r = engine.Apply(result.State, step.Seat, step.Intent);
                        break;
                    case ReplayStepKind.Hosting:
                        r = engine.ApplySystem(result.State, new SetHostingInput { Seat = step.Seat, Hosted = step.Flag, Reason = step.Reason });
                        break;
                    case ReplayStepKind.Online:
                        r = engine.ApplySystem(result.State, new SetOnlineInput { Seat = step.Seat, Online = step.Flag });
                        break;
                    default:
                        throw new InvalidOperationException($"回放第 {i} 步类型未知：{step.Kind}");
                }
                if (!r.IsOk || r.Events.Count == 0)
                    throw new InvalidOperationException($"回放第 {i} 步（{step.Kind} 座位 {step.Seat} {step.Intent?.GetType().Name}）执行失败：{r.Error}");
                result.Events.AddRange(r.Events);
            }
            return result;
        }
    }
}
