namespace DiceTycoon.Shared.Rules
{
    /// <summary>
    /// 规则中所有随机数的唯一来源（掷骰、洗牌、随机条件、AI 随机选择）。
    /// 服务器注入加密种子，测试和 Simulator 注入固定种子以便复现。
    /// </summary>
    public interface IRandom
    {
        /// <summary>返回 [minInclusive, maxExclusive) 的整数</summary>
        int Next(int minInclusive, int maxExclusive);
    }

    /// <summary>
    /// 固定种子的确定性随机数（xorshift64*）。不依赖 System.Random，
    /// 保证同一种子在服务器、Simulator、Unity 上得到完全相同的序列。
    /// </summary>
    public sealed class SeededRandom : IRandom
    {
        private ulong _state;

        public SeededRandom(ulong seed)
        {
            // 0 会让 xorshift 卡死，用 SplitMix64 打散种子
            _state = SplitMix64(seed == 0 ? 0x9E3779B97F4A7C15UL : seed);
        }

        public int Next(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            ulong range = (ulong)((long)maxExclusive - minInclusive);
            // 拒绝采样，消除取模偏差
            ulong limit = ulong.MaxValue - ulong.MaxValue % range;
            ulong r;
            do { r = NextULong(); } while (r >= limit);
            return (int)((long)minInclusive + (long)(r % range));
        }

        private ulong NextULong()
        {
            _state ^= _state >> 12;
            _state ^= _state << 25;
            _state ^= _state >> 27;
            return _state * 0x2545F4914F6CDD1DUL;
        }

        private static ulong SplitMix64(ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }
    }
}
