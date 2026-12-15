using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>错误码 → 提示文字</summary>
    public static class ErrorText
    {
        public static string Of(ErrorCode code)
        {
            switch (code)
            {
                case ErrorCode.Ok: return "成功";
                case ErrorCode.VersionMismatch: return "客户端版本过旧，请更新";
                case ErrorCode.TokenInvalid: return "登录已失效，请重新登录";
                case ErrorCode.NotLoggedIn: return "尚未登录";
                case ErrorCode.RateLimited: return "操作太频繁，请稍后再试";
                case ErrorCode.AlreadyInQueue: return "已经在匹配中";
                case ErrorCode.AlreadyInGame: return "你还有进行中的对局";
                case ErrorCode.InvalidMap: return "地图不可用";
                case ErrorCode.NotInQueue: return "不在匹配队列中";
                case ErrorCode.CharacterTaken: return "这个角色已经被选走了";
                case ErrorCode.CharSelectClosed: return "选角已结束";
                case ErrorCode.InvalidCharacter: return "角色不可用";
                case ErrorCode.GameNotFound: return "对局不存在或已结束";
                default: return "错误：" + code;
            }
        }

        public static string Of(Exception ex)
        {
            switch (ex)
            {
                case NetException n: return Of(n.Error);
                case NetTimeoutException _: return "服务器没有响应，请检查网络";
                case NetDisconnectedException d: return "连接失败：" + d.Message;
                case OperationCanceledException _: return "已取消";
                default: return ex.Message;
            }
        }
    }
}
