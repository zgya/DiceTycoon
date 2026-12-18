namespace DiceTycoon.Client.AssetLoading
{
    /// <summary>
    /// 统计正在加载中的图片数（ArtImage / ArtSprite 开始加载 +1，结束 -1）。
    /// 进入对局时加载遮罩等它归零再揭开，画面一出来就是完整的。
    /// </summary>
    public static class ArtLoadTracker
    {
        public static int Pending { get; private set; }

        public static void Begin() => Pending++;

        public static void End()
        {
            if (Pending > 0) Pending--;
        }
    }
}
