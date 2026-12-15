using DiceTycoon.Shared.Rules;

namespace Shared.Tests.Rules;

public class SeededRandomTests
{
    [Fact]
    public void 相同种子产生相同序列()
    {
        var a = new SeededRandom(1);
        var b = new SeededRandom(1);
        for (int i = 0; i < 1000; i++) Assert.Equal(a.Next(1, 7), b.Next(1, 7));
    }

    [Fact]
    public void 不同种子产生不同序列()
    {
        var a = new SeededRandom(1);
        var b = new SeededRandom(2);
        var sa = Enumerable.Range(0, 20).Select(_ => a.Next(0, 1000)).ToList();
        var sb = Enumerable.Range(0, 20).Select(_ => b.Next(0, 1000)).ToList();
        Assert.NotEqual(sa, sb);
    }

    [Fact]
    public void 结果在范围内且分布大致均匀()
    {
        var r = new SeededRandom(12345);
        var counts = new int[6];
        for (int i = 0; i < 60000; i++)
        {
            int v = r.Next(1, 7);
            Assert.InRange(v, 1, 6);
            counts[v - 1]++;
        }
        Assert.All(counts, c => Assert.InRange(c, 9000, 11000));
    }

    [Fact]
    public void 种子为0也能正常工作()
    {
        var r = new SeededRandom(0);
        var values = Enumerable.Range(0, 10).Select(_ => r.Next(0, 100)).Distinct().Count();
        Assert.True(values > 1);
    }
}
