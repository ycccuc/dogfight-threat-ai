using System.Collections;
using System.Reflection;
using DogfightThreatAI.Gameplay;
using DogfightThreatAI.Gameplay.Config;
using DogfightThreatAI.Tests.Menu;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace DogfightThreatAI.Tests.PlayMode
{
    public sealed class FlightSpawnTests
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest]
        public IEnumerator RotatedSpawnDeterminesFlightRegardlessOfArtwork()
        {
            float previousScale = Time.timeScale;
            Time.timeScale = 1f;
            var root = new GameObject("Spawn orientation test");
            var ship = ScriptableObject.CreateInstance<AircraftData>();
            var other = ScriptableObject.CreateInstance<AircraftData>();
            try
            {
                typeof(AircraftData).GetField("visualForwardOffsetDeg", Private).SetValue(other, 0f);
                var first = Spawn(root.transform, ship);
                var second = Spawn(root.transform, other);
                Assert.That(first.State.Forward.X, Is.EqualTo(1f).Within(.0001f));
                Assert.That(second.State.Heading, Is.EqualTo(first.State.Heading));
                yield return new WaitForFixedUpdate();
                Assert.That(first.State.Position.X, Is.GreaterThan(0f));
                Assert.That(second.State.Position, Is.EqualTo(first.State.Position));
            }
            finally
            {
                Time.timeScale = previousScale;
                Object.Destroy(root);
                Object.Destroy(ship);
                Object.Destroy(other);
            }
        }

        static PlayerController Spawn(Transform parent, AircraftData ship)
        {
            var go = new GameObject("Flight test");
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, Vector3.right);
            var input = go.AddComponent<IntegrationFlightInput>();
            var player = go.AddComponent<PlayerController>();
            go.GetComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
            typeof(PlayerController).GetField("ship", Private).SetValue(player, ship);
            typeof(PlayerController).GetField("inputSource", Private).SetValue(player, input);
            go.SetActive(true);
            return player;
        }
    }
}
