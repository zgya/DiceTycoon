namespace DiceTycoon.BotClient;

/// <summary>命令行参数</summary>
public sealed class BotOptions
{
    /// <summary>服务器 WebSocket 地址</summary>
    public string Server { get; set; } = "ws://127.0.0.1:5294/ws";
    /// <summary>同时运行的机器人数</summary>
    public int Count { get; set; } = 3;
    /// <summary>每个机器人打几局</summary>
    public int Games { get; set; } = 1;
    /// <summary>每局随机断线重连一次的概率</summary>
    public double DisconnectRate { get; set; }
    public int MapId { get; set; } = 1;
    public ulong Seed { get; set; } = 1;
    /// <summary>每次操作前的思考时间（毫秒）。服务器默认限流每秒 5 条，正常联调保持 250 左右</summary>
    public int ThinkMs { get; set; } = 250;
    /// <summary>多少秒没有收到任何消息视为卡死</summary>
    public int StallSec { get; set; } = 60;
    /// <summary>设备 ID 前缀（不同批次用不同前缀，避免互相顶号）</summary>
    public string Prefix { get; set; } = "bot";
    /// <summary>每局应有几个真人（检查匹配分组）；0 = 不检查</summary>
    public int ExpectHumans { get; set; } = -1;
    /// <summary>是否下载回放用 Shared 重放核对（需要服务器打开 Server:EnableDebugApi）</summary>
    public bool Verify { get; set; } = true;
    public bool Verbose { get; set; }

    public Uri ServerUri => new(Server);

    /// <summary>由 ws 地址推出 http 地址（用于调试接口）</summary>
    public Uri HttpBase
    {
        get
        {
            var u = ServerUri;
            var scheme = u.Scheme == "wss" ? "https" : "http";
            return new Uri($"{scheme}://{u.Authority}/");
        }
    }

    public static BotOptions Parse(string[] args)
    {
        var o = new BotOptions();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} 缺少参数值");
            switch (args[i])
            {
                case "--server": o.Server = Next(); break;
                case "--count": o.Count = int.Parse(Next()); break;
                case "--games": o.Games = int.Parse(Next()); break;
                case "--disconnect-rate": o.DisconnectRate = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--map": o.MapId = int.Parse(Next()); break;
                case "--seed": o.Seed = ulong.Parse(Next()); break;
                case "--think-ms": o.ThinkMs = int.Parse(Next()); break;
                case "--stall-sec": o.StallSec = int.Parse(Next()); break;
                case "--prefix": o.Prefix = Next(); break;
                case "--expect-humans": o.ExpectHumans = int.Parse(Next()); break;
                case "--no-verify": o.Verify = false; break;
                case "--verbose": o.Verbose = true; break;
                case "-h":
                case "--help":
                    PrintUsage();
                    Environment.Exit(0);
                    break;
                default: throw new ArgumentException("未知参数：" + args[i]);
            }
        }
        if (o.Count < 1 || o.Games < 1) throw new ArgumentException("--count 和 --games 必须 ≥ 1");
        if (o.DisconnectRate is < 0 or > 1) throw new ArgumentException("--disconnect-rate 取值 0–1");
        // 默认检查：3 个及以上机器人时每局应该是 3 个真人；更少时全部机器人在同一局
        if (o.ExpectHumans < 0) o.ExpectHumans = Math.Min(o.Count, 3);
        return o;
    }

    public static void PrintUsage()
    {
        Console.WriteLine("""
            BotClient：真实走 WebSocket 协议的机器人（登录 → 匹配 → 选角 → 用 IPlayerAgent 打完整局）
              --server <ws地址>        默认 ws://127.0.0.1:5294/ws
              --count <n>              机器人数，默认 3
              --games <n>              每个机器人打几局，默认 1
              --disconnect-rate <p>    每局随机断线重连一次的概率（0–1），默认 0
              --map <id>               地图，默认 1
              --seed <n>               机器人随机种子，默认 1
              --think-ms <ms>          每次操作前等待，默认 250（服务器限流每秒 5 条）
              --stall-sec <s>          多少秒收不到消息算卡死，默认 60
              --prefix <s>             设备 ID 前缀，默认 bot
              --expect-humans <n>      检查每局真人数，默认 min(count, 3)；0 不检查
              --no-verify              不下载回放核对
              --verbose                打印每局详情
            退出码：0 = 全部通过；1 = 有异常 / 卡死 / 核对失败
            """);
    }
}
