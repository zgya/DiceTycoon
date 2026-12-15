using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Shared.Rules.Effects
{
    /// <summary>不需要玩家选择的目标</summary>
    public abstract class FixedTarget : ITargetResolver
    {
        public ErrorCode Validate(GameContext gc, int owner, TargetSpec spec, TargetArgs args) => ErrorCode.Ok;

        public abstract ResolvedTarget Resolve(GameContext gc, TriggerContext ctx, TargetSpec spec);

        public IEnumerable<TargetArgs> Candidates(GameContext gc, int owner, TargetSpec spec)
        {
            yield return new TargetArgs();
        }
    }

    public sealed class SelfTarget : FixedTarget
    {
        public override ResolvedTarget Resolve(GameContext gc, TriggerContext ctx, TargetSpec spec)
        {
            var t = new ResolvedTarget { TileIndex = ctx.TileIndex };
            t.Seats.Add(ctx.Owner);
            return t;
        }
    }

    public sealed class SubjectTarget : FixedTarget
    {
        public override ResolvedTarget Resolve(GameContext gc, TriggerContext ctx, TargetSpec spec)
        {
            var t = new ResolvedTarget { TileIndex = ctx.TileIndex };
            t.Seats.Add(ctx.Subject);
            return t;
        }
    }

    public sealed class AllOpponentsTarget : FixedTarget
    {
        public override ResolvedTarget Resolve(GameContext gc, TriggerContext ctx, TargetSpec spec)
        {
            var t = new ResolvedTarget();
            foreach (var p in gc.State.Players)
                if (!p.Bankrupt && p.Seat != ctx.Owner) t.Seats.Add(p.Seat);
            return t;
        }
    }

    public sealed class ContextTileTarget : FixedTarget
    {
        public override ResolvedTarget Resolve(GameContext gc, TriggerContext ctx, TargetSpec spec)
            => new ResolvedTarget { TileIndex = ctx.TileIndex };
    }

    /// <summary>选择一名存活的对手</summary>
    public sealed class ChosenOpponentTarget : ITargetResolver
    {
        public ErrorCode Validate(GameContext gc, int owner, TargetSpec spec, TargetArgs args)
        {
            var seat = args?.PlayerSeat;
            if (!seat.HasValue || !gc.State.IsValidSeat(seat.Value)) return ErrorCode.InvalidTarget;
            if (seat.Value == owner || gc.Player(seat.Value).Bankrupt) return ErrorCode.InvalidTarget;
            return ErrorCode.Ok;
        }

        public ResolvedTarget Resolve(GameContext gc, TriggerContext ctx, TargetSpec spec)
        {
            var t = new ResolvedTarget();
            if (ctx.Args?.PlayerSeat is int seat) t.Seats.Add(seat);
            return t;
        }

        public IEnumerable<TargetArgs> Candidates(GameContext gc, int owner, TargetSpec spec)
        {
            foreach (var p in gc.State.Players)
                if (!p.Bankrupt && p.Seat != owner) yield return new TargetArgs { PlayerSeat = p.Seat };
        }
    }

    /// <summary>选择一块地产：自己的或对手的，带等级/车站过滤</summary>
    public sealed class ChosenPropertyTarget : ITargetResolver
    {
        private readonly bool _own;

        public ChosenPropertyTarget(bool own)
        {
            _own = own;
        }

        private static void Filter(TargetSpec spec, out int maxLevel, out bool notMaxLevel, out bool allowStation)
        {
            if (spec is ChosenOwnProperty o)
            {
                maxLevel = o.MaxLevel;
                notMaxLevel = o.NotMaxLevel;
                allowStation = o.AllowStation;
            }
            else
            {
                var c = (ChosenOpponentProperty)spec;
                maxLevel = c.MaxLevel;
                notMaxLevel = c.NotMaxLevel;
                allowStation = c.AllowStation;
            }
        }

        private bool Accepts(GameContext gc, int owner, TargetSpec spec, int tileIndex)
        {
            if (tileIndex < 0 || tileIndex >= gc.Map.TileCount) return false;
            var prop = gc.State.PropertyAt(tileIndex);
            if (prop == null || !prop.OwnerSeat.HasValue) return false;
            var ownerSeat = prop.OwnerSeat.Value;
            if (_own ? ownerSeat != owner : ownerSeat == owner || gc.Player(ownerSeat).Bankrupt) return false;

            Filter(spec, out var maxLevel, out var notMaxLevel, out var allowStation);
            var def = gc.PropertyDef(tileIndex);
            if (def.Kind == PropertyKind.Station && !allowStation) return false;
            if (maxLevel >= 0 && prop.Level > maxLevel) return false;
            if (notMaxLevel && prop.Level >= Economy.MaxLevel(gc, def)) return false;
            return true;
        }

        public ErrorCode Validate(GameContext gc, int owner, TargetSpec spec, TargetArgs args)
        {
            var tile = args?.TileIndex;
            return tile.HasValue && Accepts(gc, owner, spec, tile.Value) ? ErrorCode.Ok : ErrorCode.InvalidTarget;
        }

        public ResolvedTarget Resolve(GameContext gc, TriggerContext ctx, TargetSpec spec)
        {
            var t = new ResolvedTarget { TileIndex = ctx.Args?.TileIndex };
            if (t.TileIndex.HasValue)
            {
                var prop = gc.State.PropertyAt(t.TileIndex.Value);
                if (prop?.OwnerSeat is int seat) t.Seats.Add(seat);
            }
            return t;
        }

        public IEnumerable<TargetArgs> Candidates(GameContext gc, int owner, TargetSpec spec)
        {
            foreach (var prop in gc.State.Properties)
                if (Accepts(gc, owner, spec, prop.TileIndex)) yield return new TargetArgs { TileIndex = prop.TileIndex };
        }
    }

    /// <summary>选择一个数字（例如指定骰子点数）</summary>
    public sealed class ChosenNumberTarget : ITargetResolver
    {
        public ErrorCode Validate(GameContext gc, int owner, TargetSpec spec, TargetArgs args)
        {
            var s = (ChosenNumber)spec;
            var n = args?.Number;
            return n.HasValue && n.Value >= s.Min && n.Value <= s.Max ? ErrorCode.Ok : ErrorCode.InvalidTarget;
        }

        public ResolvedTarget Resolve(GameContext gc, TriggerContext ctx, TargetSpec spec)
            => new ResolvedTarget { Number = ctx.Args?.Number };

        public IEnumerable<TargetArgs> Candidates(GameContext gc, int owner, TargetSpec spec)
        {
            var s = (ChosenNumber)spec;
            for (var n = s.Min; n <= s.Max; n++) yield return new TargetArgs { Number = n };
        }
    }
}
