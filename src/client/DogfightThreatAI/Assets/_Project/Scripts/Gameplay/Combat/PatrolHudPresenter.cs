using System;
using DogfightThreatAI.Core.AI;
using DogfightThreatAI.Core.Math;
using DogfightThreatAI.Gameplay.Adapters;
using DogfightThreatAI.Gameplay.Config;
using DogfightThreatAI.UI.Battle;
using UnityEngine;

namespace DogfightThreatAI.Gameplay.Combat
{
    /// <summary>把关卡坐标和模拟状态转换成单机与联机共用的 HUD 显示值。</summary>
    public sealed class PatrolHudPresenter
    {
        static readonly string[] Directions = { "北", "东北", "东", "东南", "南", "西南", "西", "西北" };
        const float NearbyDistanceSquared = 12f;
        const int DistanceStep = 5;
        readonly Bounds2D arena;
        PatrolMissionHud hud;
        PatrolMissionLayout layout;
        bool[] announced;
        string[] collectors;
        float feedbackUntil;

        public PatrolHudPresenter(Bounds2D arena)
        {
            if (!(arena.Width > 0f && arena.Height > 0f))
            {
                throw new ArgumentException("空域图需要有效的地图尺寸。", nameof(arena));
            }
            this.arena = arena;
        }

        // 同一投影用于图上所有标记，支持不以原点为中心的关卡。
        public Vector2 ChartPosition(Vec2 point)
        {
            return new Vector2((point.X - arena.Min.X) / arena.Width, (point.Y - arena.Min.Y) / arena.Height);
        }

        public PatrolMissionHud Create(Transform parent, string name, PatrolMissionLayout layout, Action retry, Action leave)
        {
            var root = new GameObject(name, typeof(RectTransform));
            root.transform.SetParent(parent, false);
            hud = root.AddComponent<PatrolMissionHud>();
            this.layout = layout;
            announced = new bool[layout.Pickups.Length];
            collectors = new string[announced.Length];
            Build(hud, layout, retry, leave);
            return hud;
        }

        public void PresentPickup(int index, int count, PatrolMissionEffects effects, string collector = null)
        {
            // 联机快照会重复带上已经拾取的条目，每件物品只播放一次提示。
            if (!announced[index])
            {
                announced[index] = true;
                effects.Collect(index);
                hud.ShowPickup($"{collector ?? "已拾取"}  {layout.Pickups[index].name}  {count}/{announced.Length}");
            }
            else if (collectors[index] == collector)
            {
                return;
            }
            collectors[index] = collector;
            hud.PresentCollection(index, layout.Pickups[index].name, true, count, collector);
        }

        public void Feedback(string message, bool damage, float seconds)
        {
            hud.PresentFeedback(message, damage);
            feedbackUntil = Time.unscaledTime + seconds;
        }

        public void UpdateFeedback()
        {
            if (feedbackUntil > 0f && Time.unscaledTime >= feedbackUntil)
            {
                feedbackUntil = 0f;
                hud.PresentFeedback("", false);
            }
        }

        public static SpriteRenderer CreateAircraft(Transform parent, PatrolMissionLayout layout, string name)
        {
            var aircraft = new GameObject(name);
            aircraft.transform.SetParent(parent, false);
            var sprite = aircraft.AddComponent<SpriteRenderer>();
            sprite.sprite = layout.EnemyAircraft.BodySprite;
            sprite.sortingOrder = 12;
            return sprite;
        }

        public void Build(PatrolMissionHud hud, PatrolMissionLayout layout, Action retry, Action leave)
        {
            hud.Build(Array.ConvertAll(layout.Sectors, s => s.name),
                Array.ConvertAll(layout.Sectors, s => ChartPosition(s.center.ToCore())),
                Array.ConvertAll(layout.Pickups, p => p.name),
                Array.ConvertAll(layout.Pickups, p => ChartPosition(p.position.ToCore())), retry, leave);
        }

        public static string Alert(PatrolContact contact)
        {
            return contact switch
            {
                PatrolContact.Confirmed => "敌机已发现你",
                PatrolContact.Lost => "敌机正在搜索",
                PatrolContact.Suspicious => "敌机起疑",
                _ => ""
            };
        }

        // 极近时方向容易跳变，使用统一的近距离提示。
        public static string Bearing(Vec2 relative)
        {
            if (relative.SqrMagnitude < NearbyDistanceSquared)
            {
                return "附近";
            }
            float degrees = Mathf.Atan2(relative.X, relative.Y) * Mathf.Rad2Deg;
            float step = 360f / Directions.Length;
            return Directions[Mathf.RoundToInt(Mathf.Repeat(degrees, 360f) / step) % Directions.Length];
        }

        public static string Echo(Vec2 relative)
        {
            int distance = Mathf.Max(1, Mathf.RoundToInt(relative.Magnitude / DistanceStep)) * DistanceStep;
            return $"末架回波  {Bearing(relative)} · 约 {distance}";
        }
    }
}
