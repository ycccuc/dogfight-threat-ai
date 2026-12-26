using DogfightThreatAI.Core.AI.Config;
using UnityEngine;

namespace DogfightThreatAI.Gameplay.Config
{
    [CreateAssetMenu(menuName = "DogfightThreatAI/Patrol Profile", fileName = "PatrolProfile")]
    public sealed class PatrolProfileData : ScriptableObject
    {
        [SerializeField, Tooltip("距离用世界单位，半视角用度，证据变化率按每秒计算。")]
        PerceptionSettings perception = PerceptionSettings.Default;

        [SerializeField, Tooltip("速度用世界单位/秒，转向用度/秒。内外航线比例相对巡逻区半尺寸。")]
        NavigationSettings navigation = NavigationSettings.Default;

        [SerializeField, Tooltip("瞄准容差用弧度。左右射击间隔按巡逻成员的搜索方向区分。")]
        EngagementSettings engagement = EngagementSettings.Default;

        public PatrolProfile ToSpec() => new PatrolProfile(perception, navigation, engagement);
    }
}
