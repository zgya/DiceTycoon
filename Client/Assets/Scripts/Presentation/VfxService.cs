using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Core;
using UnityEngine;

namespace DiceTycoon.Client.Presentation
{
    /// <summary>
    /// 棋盘上的粒子特效（提示词 ⑪，Architecture §7.7）：购买星星、升级光柱、破产灰烟。
    /// 粒子系统在代码里创建（不需要 Prefab），每种特效一个对象池：播完回收，不反复创建销毁。
    /// 贴图用 fx_* 正式图（通过 AssetService 加载，按精灵取图，兼容图集），没加载到时用圆形占位。
    /// 金币拖尾在界面层（CoinFlyLayer），因为 HUD 是 Screen Space Overlay 画布，粒子系统画不上去。
    /// 事件播放器跳过动画（Tween.Instant）时不放特效。
    /// </summary>
    public sealed class VfxService : MonoBehaviour
    {
        public enum Kind
        {
            BuyStars,
            UpgradePillar,
            BankruptSmoke,
        }

        /// <summary>画在所有格子、建筑、棋子之上</summary>
        public int SortingOrder = 32000;

        private readonly Dictionary<Kind, Stack<ParticleSystem>> _pools = new Dictionary<Kind, Stack<ParticleSystem>>();
        private readonly Dictionary<Kind, Material> _materials = new Dictionary<Kind, Material>();
        private readonly List<string> _loadedArt = new List<string>();
        private readonly Dictionary<Kind, Sprite> _sprites = new Dictionary<Kind, Sprite>();
        private readonly List<(Kind kind, ParticleSystem ps)> _all = new List<(Kind, ParticleSystem)>();
        private Material _baseMaterial;

        private void Awake()
        {
            // 用项目默认的精灵材质（和渲染管线匹配），粒子按精灵贴图画
            var probe = new GameObject("probe", typeof(SpriteRenderer));
            _baseMaterial = probe.GetComponent<SpriteRenderer>().sharedMaterial;
            Destroy(probe);
            foreach (Kind k in Enum.GetValues(typeof(Kind)))
            {
                _pools[k] = new Stack<ParticleSystem>();
                _materials[k] = new Material(_baseMaterial) { name = "vfx_" + k, mainTexture = Placeholder.Circle.texture };
            }
            if (App.IsInitialized)
            {
                LoadArtAsync(Kind.BuyStars, ArtNames.Star).Forget();
                LoadArtAsync(Kind.UpgradePillar, ArtNames.Sparkle).Forget();
                LoadArtAsync(Kind.BankruptSmoke, ArtNames.Smoke).Forget();
            }
        }

        private async UniTaskVoid LoadArtAsync(Kind kind, string art)
        {
            var sprite = await App.Assets.LoadSpriteAsync(art, this.GetCancellationTokenOnDestroy());
            if (sprite == null) return;
            if (this == null)
            {
                App.Assets.Release(art);
                return;
            }
            _loadedArt.Add(art);
            _sprites[kind] = sprite;
            // 已经创建的粒子也换成正式图
            foreach (var (k, ps) in _all)
                if (k == kind && ps != null) ApplySprite(kind, ps);
        }

        /// <summary>
        /// 粒子用 Sprite 模式取图：精灵在图集里时 sprite.texture 是整张图集，必须按精灵的 UV 取，不能直接当贴图用。
        /// </summary>
        private void ApplySprite(Kind kind, ParticleSystem ps)
        {
            if (!_sprites.TryGetValue(kind, out var sprite) || sprite == null) return;
            var tsa = ps.textureSheetAnimation;
            tsa.enabled = true;
            tsa.mode = ParticleSystemAnimationMode.Sprites;
            while (tsa.spriteCount > 0) tsa.RemoveSprite(0);
            tsa.AddSprite(sprite);
            _materials[kind].mainTexture = sprite.texture;
        }

        // ================= 对外 =================

        /// <summary>买地：一圈星星向四周迸开后落下，带上买家的颜色</summary>
        public void BuyStars(Vector3 world, Color color) => Play(Kind.BuyStars, world, color);

        /// <summary>升级：从格子升起的金色光柱</summary>
        public void UpgradePillar(Vector3 world) => Play(Kind.UpgradePillar, world, new Color(1f, 0.9f, 0.45f));

        /// <summary>破产：棋子身上冒出的灰烟</summary>
        public void BankruptSmoke(Vector3 world) => Play(Kind.BankruptSmoke, world, new Color(0.55f, 0.55f, 0.58f));

        public void Play(Kind kind, Vector3 world, Color color)
        {
            if (Tween.Instant) return;
            var ps = _pools[kind].Count > 0 ? _pools[kind].Pop() : Create(kind);
            ps.transform.position = world;
            var main = ps.main;
            main.startColor = color;
            // 加速播放时粒子也跟着快
            main.simulationSpeed = Mathf.Max(1f, Tween.Speed);
            ps.gameObject.SetActive(true);
            ps.Clear(true);
            ps.Play(true);
            ReturnLaterAsync(kind, ps, main.duration + main.startLifetime.constantMax + 0.1f, this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid ReturnLaterAsync(Kind kind, ParticleSystem ps, float seconds, CancellationToken ct)
        {
            try
            {
                await UniTask.Delay(TimeSpan.FromSeconds(seconds / Mathf.Max(1f, Tween.Speed)), DelayType.UnscaledDeltaTime, cancellationToken: ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (ps == null) return;
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.gameObject.SetActive(false);
            _pools[kind].Push(ps);
        }

        /// <summary>当前池里闲置的数量（调试用）</summary>
        public int Pooled(Kind kind) => _pools[kind].Count;

        // ================= 创建 =================

        private ParticleSystem Create(Kind kind)
        {
            var go = new GameObject("Vfx_" + kind);
            go.transform.SetParent(transform, false);
            go.SetActive(false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.useUnscaledTime = true;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            var emission = ps.emission;
            emission.rateOverTime = 0;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = _materials[kind];
            renderer.sortingOrder = SortingOrder;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;

            _all.Add((kind, ps));
            ApplySprite(kind, ps);
            switch (kind)
            {
                case Kind.BuyStars:
                    SetupStars(ps);
                    break;
                case Kind.UpgradePillar:
                    SetupPillar(ps, renderer);
                    break;
                case Kind.BankruptSmoke:
                    SetupSmoke(ps);
                    break;
            }
            return ps;
        }

        private static void SetupStars(ParticleSystem ps)
        {
            var main = ps.main;
            main.duration = 0.1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 0.95f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 3.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.24f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2);
            main.gravityModifier = 0.55f;
            main.maxParticles = 32;
            ps.emission.SetBursts(new[] { new ParticleSystem.Burst(0, 16) });

            // 在 XY 平面里向四周迸开（2D 正交镜头）
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.15f;
            shape.arc = 180;
            shape.rotation = Vector3.zero;

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-4f, 4f);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.6f), new Keyframe(0.15f, 1.15f), new Keyframe(1, 0)));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = Gradient(Color.white, 1f, Color.white, 0f, 0.7f);
        }

        private static void SetupPillar(ParticleSystem ps, ParticleSystemRenderer renderer)
        {
            var main = ps.main;
            main.duration = 0.55f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.85f);
            main.startSpeed = 0;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
            main.maxParticles = 80;
            var emission = ps.emission;
            emission.rateOverTime = 90;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0, 12) });

            // 沿格子宽度的一条线上往上升
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.SingleSidedEdge;
            shape.radius = 0.32f;
            shape.rotation = Vector3.zero;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
            vel.y = new ParticleSystem.MinMaxCurve(2.2f, 3.8f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            // 拉长成光条
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.12f;
            renderer.lengthScale = 2.5f;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 1), new Keyframe(1, 0.3f)));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = Gradient(Color.white, 1f, new Color(1f, 0.85f, 0.4f), 0f, 0.5f);
        }

        private static void SetupSmoke(ParticleSystem ps)
        {
            var main = ps.main;
            main.duration = 0.6f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.4f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2);
            main.maxParticles = 40;
            var emission = ps.emission;
            emission.rateOverTime = 22;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0, 8) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.18f;
            shape.arc = 360;
            shape.rotation = Vector3.zero;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
            vel.y = new ParticleSystem.MinMaxCurve(0.4f, 0.8f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.8f, 0.8f);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.6f), new Keyframe(1, 2.2f)));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = Gradient(Color.white, 0.75f, Color.white, 0f, 0.35f);
        }

        /// <summary>两段渐变：颜色 a→b，透明度 alphaA→alphaB，alphaHold 之前保持 alphaA</summary>
        private static ParticleSystem.MinMaxGradient Gradient(Color a, float alphaA, Color b, float alphaB, float alphaHold)
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(a, 0), new GradientColorKey(b, 1) },
                new[] { new GradientAlphaKey(alphaA, 0), new GradientAlphaKey(alphaA, alphaHold), new GradientAlphaKey(alphaB, 1) });
            return new ParticleSystem.MinMaxGradient(g);
        }

        private void OnDestroy()
        {
            if (App.IsInitialized)
                foreach (var art in _loadedArt)
                    App.Assets.Release(art);
            foreach (var m in _materials.Values)
                if (m != null) Destroy(m);
        }
    }
}
