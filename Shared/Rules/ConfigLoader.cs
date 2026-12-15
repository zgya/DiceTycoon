using System;
using System.IO;
using DiceTycoon.Config;
using Luban;

namespace DiceTycoon.Shared.Rules
{
    /// <summary>
    /// 加载 Luban 生成的配表（Shared/Data/*.bytes）。
    /// 服务器 / 测试 / Simulator 从目录加载；Unity 客户端通过 AssetService 读取字节后调用 Load。
    /// </summary>
    public static class ConfigLoader
    {
        /// <summary>按表文件名（不含扩展名，例如 "tbcard"）读取字节</summary>
        public static Tables Load(Func<string, byte[]> readBytes)
        {
            if (readBytes == null) throw new ArgumentNullException(nameof(readBytes));
            return new Tables(name => new ByteBuf(readBytes(name)));
        }

        /// <summary>从目录加载，例如 AppContext.BaseDirectory/Data</summary>
        public static Tables LoadFromDirectory(string dataDir)
        {
            return Load(name => File.ReadAllBytes(Path.Combine(dataDir, name + ".bytes")));
        }

        /// <summary>默认位置：程序输出目录下的 Data/（Shared.csproj 会把数据复制过去）</summary>
        public static Tables LoadDefault()
        {
            return LoadFromDirectory(Path.Combine(AppContext.BaseDirectory, "Data"));
        }
    }
}
