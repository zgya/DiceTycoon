using DiceTycoon.Config;
using System.Text.RegularExpressions;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;

namespace Shared.Tests.Config;

/// <summary>配表加载时校验（docs/ConfigTables.md §6）</summary>
public class ConfigTableTests
{
    private static readonly Tables T = ConfigLoader.LoadDefault();

    [Fact]
    public void 所有表都能加载()
    {
        Assert.NotEmpty(T.TbMap.DataList);
        Assert.NotEmpty(T.TbTile.DataList);
        Assert.NotEmpty(T.TbProperty.DataList);
        Assert.NotEmpty(T.TbCard.DataList);
        Assert.NotEmpty(T.TbCharacter.DataList);
        Assert.NotEmpty(T.TbSkill.DataList);
        Assert.NotEmpty(T.TbBuff.DataList);
        Assert.NotEmpty(T.TbAiName.DataList);
        Assert.True(T.TbConstant.InitialCash > 0);
        Assert.True(T.TbAiConfig.SafeCashMin > 0);
    }

    [Fact]
    public void 每张地图的格子编号连续且数量正确()
    {
        foreach (var map in T.TbMap.DataList)
        {
            var tiles = T.TbTile.DataList.Where(t => t.MapId == map.Id).OrderBy(t => t.Index).ToList();
            Assert.Equal(map.TileCount, tiles.Count);
            for (int i = 0; i < tiles.Count; i++)
            {
                Assert.Equal(i, tiles[i].Index);
                Assert.Equal(map.Id * 1000 + i, tiles[i].Id);
            }
            Assert.Single(tiles, t => t.Type == TileType.Start);
            Assert.Single(tiles, t => t.Type == TileType.Jail);
            Assert.Equal(TileType.Start, tiles[map.StartIndex].Type);
            Assert.Equal(TileType.Jail, tiles[map.JailIndex].Type);
        }
    }

    [Fact]
    public void 地产格必须关联同地图且类型匹配的地产()
    {
        foreach (var tile in T.TbTile.DataList)
        {
            bool isProperty = tile.Type is TileType.Property or TileType.Station;
            Assert.Equal(isProperty, tile.PropertyId.HasValue);
            if (!isProperty) continue;

            var p = tile.PropertyId_Ref;
            Assert.NotNull(p);
            Assert.Equal(tile.MapId, p.MapId);
            Assert.Equal(tile.Id, p.Id);
            Assert.Equal(tile.Type == TileType.Station ? PropertyKind.Station : PropertyKind.Land, p.Kind);
        }
    }

    [Fact]
    public void 租金表长度正确且单调递增()
    {
        foreach (var p in T.TbProperty.DataList)
        {
            int expected = p.Kind == PropertyKind.Land
                ? T.TbConstant.MaxLevel + 1
                : T.TbTile.DataList.Count(t => t.MapId == p.MapId && t.Type == TileType.Station);
            Assert.Equal(expected, p.Rents.Count);
            for (int i = 1; i < p.Rents.Count; i++) Assert.True(p.Rents[i] > p.Rents[i - 1], $"{p.Name} 租金应递增");
            Assert.True(p.Price > 0);
            if (p.Kind == PropertyKind.Land)
            {
                Assert.NotNull(p.ColorGroupId);
                Assert.True(p.UpgradeCost > 0);
            }
            else
            {
                Assert.Null(p.ColorGroupId);
            }
        }
    }

    [Fact]
    public void 每个色组至少两块地产()
    {
        foreach (var g in T.TbColorGroup.DataList)
        {
            int count = T.TbProperty.DataList.Count(p => p.ColorGroupId == g.Id);
            Assert.True(count >= 2, $"色组 {g.Name} 只有 {count} 块地产");
        }
    }

    [Fact]
    public void 角色技能类型正确()
    {
        foreach (var c in T.TbCharacter.DataList)
        {
            Assert.Equal(SkillKind.Passive, c.PassiveSkillId_Ref.Kind);
            Assert.Equal(SkillKind.Active, c.ActiveSkillId_Ref.Kind);
            Assert.True(c.ActiveSkillId_Ref.UsesPerGame >= 1);
        }
    }

    [Fact]
    public void 卡牌配置合理()
    {
        foreach (var card in T.TbCard.DataList)
        {
            Assert.True(card.Copies >= 1, card.Id);
            Assert.NotEmpty(card.Rules);
            if (card.MapId != 0) Assert.NotNull(T.TbMap.GetOrDefault(card.MapId));
            var expectedTrigger = card.UseMode switch
            {
                CardUseMode.Instant => TriggerType.OnDraw,
                CardUseMode.HandActive => TriggerType.OnUse,
                _ => (TriggerType?)null,
            };
            if (expectedTrigger.HasValue)
                Assert.All(card.Rules, r => Assert.Equal(expectedTrigger.Value, r.Trigger));
        }
    }

    /// <summary>资源命名规则（CLAUDE.md）：&lt;类别&gt;_&lt;主题&gt;_&lt;名称&gt;_&lt;编号&gt;，与客户端 AssetNames 一致</summary>
    private static readonly Regex AssetName = new("^[a-z]+_[a-z0-9]+_[a-z0-9]+(?:_[a-z0-9]+)*_[0-9]{2,}$");

    [Fact]
    public void 音效表_触发键对应真实事件且资源名合规()
    {
        var events = typeof(GameEvent).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(GameEvent)) && !t.IsAbstract)
            .Select(t => t.Name).ToHashSet();
        Assert.NotEmpty(T.TbSound.DataList);
        foreach (var s in T.TbSound.DataList)
        {
            var head = s.Id.Split('.')[0];
            Assert.True(head is "Ui" or "Bgm" || events.Contains(head), $"未知的触发键 {s.Id}");
            Assert.NotEmpty(s.Clips);
            var category = head == "Bgm" ? "bgm_" : "sfx_";
            Assert.All(s.Clips, c => Assert.True(AssetName.IsMatch(c) && c.StartsWith(category), $"{s.Id} 的资源名不合规：{c}"));
            Assert.InRange(s.Volume, 0f, 1f);
            Assert.InRange(s.PitchJitter, 0f, 0.5f);
        }
        foreach (var key in new[] { "Bgm.Lobby", "Bgm.Game", "Bgm.Win", "Bgm.Lose", "Ui.Tap" })
            Assert.NotNull(T.TbSound.GetOrDefault(key));
        foreach (var map in T.TbMap.DataList.Where(m => !string.IsNullOrEmpty(m.Bgm)))
            Assert.Matches(AssetName, map.Bgm);
    }

    [Fact]
    public void 雪绒镇数据与GDD一致()
    {
        Assert.Equal(15000, T.TbConstant.InitialCash);
        Assert.Equal(1500, T.TbConstant.PassStartReward);
        Assert.Equal(18, T.TbProperty.DataList.Count(p => p.MapId == 1 && p.Kind == PropertyKind.Land));
        Assert.Equal(4, T.TbProperty.DataList.Count(p => p.MapId == 1 && p.Kind == PropertyKind.Station));
        Assert.Equal(10, T.TbCard.DataList.Count(c => c.Deck == DeckType.Chance));
        Assert.Equal(10, T.TbCard.DataList.Count(c => c.Deck == DeckType.Fate));
        Assert.Equal(4, T.TbCharacter.DataList.Count);
        Assert.Equal(new[] { 420, 2100, 6300, 12600, 18900 }, T.TbProperty.Get(1031).Rents);
    }
}
