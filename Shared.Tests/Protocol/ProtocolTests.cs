using System.Reflection;
using DiceTycoon.Shared.Protocol;
using MessagePack;

namespace Shared.Tests.Protocol;

public class ProtocolTests
{
    [Fact]
    public void 所有消息类型都已登记且编号唯一()
    {
        var messageTypes = typeof(Envelope).Assembly.GetTypes()
            .Where(t => t.Namespace == "DiceTycoon.Shared.Protocol" && (t.Name.EndsWith("Req") || t.Name.EndsWith("Resp") || t.Name.EndsWith("Push")))
            .ToList();
        var registered = ProtocolSerializer.RegisteredTypes.ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var t in messageTypes) Assert.True(registered.ContainsKey(t), $"{t.Name} 未在 ProtocolSerializer 登记");
        Assert.Equal(registered.Count, registered.Values.Distinct().Count());
    }

    [Fact]
    public void 所有GameEvent和Intent子类都有UnionTag()
    {
        AssertUnionComplete(typeof(GameEvent));
        AssertUnionComplete(typeof(Intent));
    }

    private static void AssertUnionComplete(Type baseType)
    {
        var tagged = baseType.GetCustomAttributes<UnionTagAttribute>().ToList();
        var taggedTypes = tagged.Select(a => GetUnionSubType(a)).ToHashSet();
        var subTypes = baseType.Assembly.GetTypes().Where(t => t.IsSubclassOf(baseType) && !t.IsAbstract);
        foreach (var t in subTypes) Assert.Contains(t, taggedTypes);
    }

    private static Type GetUnionSubType(UnionTagAttribute attr)
    {
        var prop = attr.GetType().GetProperties().First(p => p.PropertyType == typeof(Type));
        return (Type)prop.GetValue(attr)!;
    }

    [Fact]
    public void 请求经过Envelope往返后内容不变()
    {
        var req = new IntentReq
        {
            GameId = "g1",
            Intent = new UseSkillIntent { SkillId = "doudou_active", Args = new TargetArgs { Number = 5 } },
        };
        var frame = ProtocolSerializer.Pack(req, reqId: 42);
        var obj = ProtocolSerializer.Unpack(frame, out var env);

        Assert.Equal(MsgType.IntentReq, env.Type);
        Assert.Equal(42u, env.ReqId);
        var back = Assert.IsType<IntentReq>(obj);
        Assert.Equal("g1", back.GameId);
        var skill = Assert.IsType<UseSkillIntent>(back.Intent);
        Assert.Equal("doudou_active", skill.SkillId);
        Assert.Equal(5, skill.Args.Number);
        Assert.Null(skill.Args.TileIndex);
    }

    [Fact]
    public void 多态事件列表往返后类型和字段不变()
    {
        var push = new GameEventsPush
        {
            GameId = "g1",
            Events = new List<GameEvent>
            {
                new TurnStartedEvent { Seq = 1, Seat = 2 },
                new DiceRolledEvent { Seq = 2, Seat = 2, Values = new[] { 3, 4 }, Total = 7 },
                new PlayerMovedEvent { Seq = 3, Seat = 2, From = 30, Path = new List<int> { 31, 0, 1 }, To = 1, Kind = MoveKind.Walk },
                new CardAddedToHandEvent { Seq = 4, Seat = 2, InstanceId = null, CardId = null, HandCount = 1 },
                new PropertyOwnerChangedEvent { Seq = 5, TileIndex = 9, FromSeat = 1, ToSeat = null, Reason = OwnerChangeReason.Sold, Amount = 1000 },
            },
        };
        var back = (GameEventsPush)ProtocolSerializer.Unpack(ProtocolSerializer.Pack(push), out _);

        Assert.Equal(5, back.Events.Count);
        Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, back.Events.Select(e => e.Seq));
        Assert.Equal(new[] { 3, 4 }, Assert.IsType<DiceRolledEvent>(back.Events[1]).Values);
        Assert.Equal(new[] { 31, 0, 1 }, Assert.IsType<PlayerMovedEvent>(back.Events[2]).Path);
        Assert.Null(Assert.IsType<CardAddedToHandEvent>(back.Events[3]).InstanceId);
        var owner = Assert.IsType<PropertyOwnerChangedEvent>(back.Events[4]);
        Assert.Equal(1, owner.FromSeat);
        Assert.Null(owner.ToSeat);
    }

    [Fact]
    public void 每个登记的消息都能用默认实例往返()
    {
        foreach (var (type, msgType) in ProtocolSerializer.RegisteredTypes.Select(kv => (kv.Key, kv.Value)))
        {
            var instance = Activator.CreateInstance(type)!;
            var pack = typeof(ProtocolSerializer).GetMethod(nameof(ProtocolSerializer.Pack))!.MakeGenericMethod(type);
            var frame = (byte[])pack.Invoke(null, new[] { instance, (object)0u })!;
            var back = ProtocolSerializer.Unpack(frame, out var env);
            Assert.Equal(msgType, env.Type);
            Assert.IsType(type, back);
        }
    }
}
