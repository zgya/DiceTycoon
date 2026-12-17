using System;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Audio;
using DiceTycoon.Client.Board;
using DiceTycoon.Client.UI;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using UnityEngine;

namespace DiceTycoon.Client.Presentation
{
    /// <summary>事件表现用到的场景对象（Game 场景提供）</summary>
    public sealed class PresentationContext
    {
        public BoardView Board;
        public BoardCamera Camera;
        public GameHud Hud;
        public Tables Tables;
        public ClientLookup Lookup;
        /// <summary>音效（可以为空：编辑器测试时没有 App）</summary>
        public AudioService Audio;
        /// <summary>粒子特效（可以为空）</summary>
        public VfxService Vfx;
        /// <summary>本人座位</summary>
        public int MySeat;
        /// <summary>GameOver 表现结束时打开结算页</summary>
        public Action<GameOverEvent> GameOver;

        public static readonly Color Gain = new Color32(0xFF, 0xE0, 0x66, 0xFF);
        public static readonly Color Loss = new Color32(0xFF, 0x7A, 0x7A, 0xFF);
        public static readonly Color Neutral = new Color32(0xE8, 0xF1, 0xFF, 0xFF);

        public string Name(int seat) => seat == MySeat ? "你" : Lookup.Nickname(seat);

        /// <summary>棋子头顶的位置；没有棋子时用格子 0</summary>
        public Vector3 Above(int seat, float up = 0.6f)
        {
            var pawn = Board.Pawn(seat);
            return (pawn != null ? pawn.transform.position : Board.TileWorld(0)) + Vector3.up * up;
        }

        public Vector3 AboveTile(int tile, float up = 0.6f) => Board.TileWorld(tile) + Vector3.up * up;

        /// <summary>按触发键播放音效（配表 TbSound）；事件类名本身的音效由 EventPlayer 自动触发，这里用于“事件类名.场合”</summary>
        public void Sfx(string cue)
        {
            if (Audio != null) Audio.Play(cue);
        }

        /// <summary>头像换表情，棋子做对应的动作</summary>
        public void Mood(int seat, AvatarMood mood, float seconds = 2f)
        {
            Hud.SetMood(seat, mood, seconds);
            var pawn = Board.Pawn(seat);
            if (pawn != null && pawn.Animator != null) pawn.Animator.Play(mood);
        }

        public void Float(string text, Color color, Vector3 world, float delay = 0, string icon = null)
            => Hud.floatText.Show(text, color, world, delay, icon);
    }
}
