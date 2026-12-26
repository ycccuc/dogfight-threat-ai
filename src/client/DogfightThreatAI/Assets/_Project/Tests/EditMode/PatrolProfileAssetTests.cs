#if UNITY_EDITOR
using DogfightThreatAI.Core.AI;
using DogfightThreatAI.Core.AI.Config;
using DogfightThreatAI.Core.Combat;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Gameplay.Config;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DogfightThreatAI.Tests.EditMode
{
    public sealed class PatrolProfileAssetTests
    {
        const string Settings = "Assets/_Project/Settings/";

        [Test]
        public void RiverValleyReferencesTheDefaultPatrolAsset()
        {
            var layout = AssetDatabase.LoadAssetAtPath<PatrolMissionLayout>(Settings + "Maps/RiverValleyMission.asset");
            var profile = AssetDatabase.LoadAssetAtPath<PatrolProfileData>(Settings + "AI/Patrol/DefaultPatrol.asset");
            Assert.That(layout.IsConfigured, Is.True);
            Assert.That(layout.PatrolProfile, Is.SameAs(profile));
            Assert.That(profile.ToSpec(), Is.EqualTo(PatrolProfile.WithSight(27, 57)));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void ProfileChangesOnlyApplyToNewMissions(int players)
        {
            var map = AssetDatabase.LoadAssetAtPath<BattleMapData>(Settings + "Maps/RiverValley.asset");
            var layout = Object.Instantiate(AssetDatabase.LoadAssetAtPath<PatrolMissionLayout>(
                Settings + "Maps/RiverValleyMission.asset"));
            var profile = Object.Instantiate(layout.PatrolProfile);
            try
            {
                var bindings = new SerializedObject(layout);
                bindings.FindProperty("patrolProfile").objectReferenceValue = profile;
                bindings.ApplyModifiedPropertiesWithoutUndo();
                var original = layout.CreateMission(map.Arena, players);
                var fields = new SerializedObject(profile);
                fields.FindProperty("perception.SightRange").floatValue = 2f;
                fields.ApplyModifiedPropertiesWithoutUndo();
                var modified = layout.CreateMission(map.Arena, players);

                var enemy = original.EnemyFrame(0).Current;
                var player = FlightState.At(enemy.Position + enemy.Forward * 8f);
                var frames = new AircraftCombatFrame[players];
                for (int i = 0; i < players; i++)
                {
                    frames[i] = new AircraftCombatFrame(player, player, .42f, false);
                }
                original.TickTeam(.02f, frames);
                modified.TickTeam(.02f, frames);
                Assert.That(original.EnemyContactFor(0, players), Is.EqualTo(PatrolContact.Suspicious));
                Assert.That(modified.EnemyContactFor(0, players), Is.EqualTo(PatrolContact.None));
            }
            finally
            {
                Object.DestroyImmediate(profile);
                Object.DestroyImmediate(layout);
            }
        }
    }
}
#endif
