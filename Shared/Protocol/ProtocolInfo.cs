namespace DiceTycoon.Shared.Protocol
{
    /// <summary>
    /// 协议版本。Shared 同时编进服务器和客户端（客户端里是热更新程序集），
    /// 两边的规则、协议、配表必须一致，所以登录时校验这个版本号。
    /// 改了 Shared 里客户端会用到的内容（协议、事件、ClientGame、配表）就 +1，
    /// 服务器和客户端热更新要一起发布（见 docs/HotUpdate.md）。
    /// </summary>
    public static class ProtocolInfo
    {
        public const int Version = 1;
    }
}
