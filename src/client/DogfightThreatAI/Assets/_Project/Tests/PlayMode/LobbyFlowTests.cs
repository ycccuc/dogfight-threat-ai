using System.Collections;
using System.Linq;
using DogfightThreatAI.Gameplay.Combat;
using DogfightThreatAI.UI;
using DogfightThreatAI.UI.Lobby;
using DogfightThreatAI.UI.Menu;
using DogfightThreatAI.UI.Navigation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;
using UnityEngine.UI;

namespace DogfightThreatAI.Tests.Menu
{
    public sealed class LobbyFlowTests
    {
        [TestCase("lobby", 0, 0, false, "旁观关闭")]
        [TestCase("lobby", 1, 0, true, "可旁观")]
        [TestCase("loading", 1, 0, false, "旁观暂停")]
        [TestCase("battle", 1, 0, true, "可旁观")]
        [TestCase("battle", 1, 1, false, "旁观已满")]
        public void WatchAvailabilityIsIndependentOfPlayerSeats(string stage, int capacity, int viewers,
            bool canWatch, string label)
        {
            var room = new RoomListing { stage = stage, players = 4, capacity = 4,
                spectatorCapacity = capacity, spectators = viewers };
            Assert.That(room.CanJoin, Is.False);
            Assert.That(room.CanWatch, Is.EqualTo(canWatch));
            Assert.That(LobbyConnectionPanel.DescribeWatch(room).Label, Is.EqualTo(label));
        }

#if UNITY_EDITOR
        [Test]
        public void RoomBrowserHonorsOwnerOptInAndRoutesWatchClicksSeparately()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/Prefabs/Lobby/RoomBrowser.prefab");
            var root = Object.Instantiate(prefab);
            try
            {
                var view = root.GetComponent<RoomBrowserView>();
                Button Find(string name) => root.GetComponentsInChildren<Button>().Single(b => b.name == name);
                bool? allowed = null;
                int watches = 0;
                view.Bind(() => { }, () => { }, () => Assert.Fail("Unexpected player join"), () => watches++,
                    () => { }, () => { }, () => { }, (_, __, optIn) => allowed = optIn);
                view.SetActions(true, false, false, true);
                Assert.That(Find("Watch room").interactable, Is.False);
                Find("CreateRoom").onClick.Invoke();
                Assert.That(view.IsBrowsing, Is.False);
                Find("Allow room spectators").onClick.Invoke();
                Find("ConfirmRoomForm").onClick.Invoke();
                Assert.That(allowed, Is.True);
                view.CloseRoomForm();
                Find("CreateRoom").onClick.Invoke();
                Find("ConfirmRoomForm").onClick.Invoke();
                Assert.That(allowed, Is.False);
                view.CloseRoomForm();
                Assert.That(view.IsBrowsing, Is.True);
                view.SetActions(true, false, true, true);
                Assert.That(Find("Join").interactable, Is.False);
                var watch = Find("Watch room");
                Assert.That(watch.IsInteractable(), Is.True);
                watch.OnPointerClick(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current));
                Assert.That(watches, Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
#endif

        [UnityTest]
        public IEnumerator MenuLobbyShowsRoomBrowserAndReturnsToMainMenu()
        {
            Time.timeScale = 1f;
            yield return SceneManager.LoadSceneAsync(SceneNavigation.StartMenuScene);
            var menu = Object.FindObjectOfType<MainMenuController>();
            menu.RevealMenu();
            yield return new WaitForSecondsRealtime(1.2f);
#if UNITY_EDITOR
            SceneManager.sceneLoaded += UseClientLobby;
#endif
            try
            {
                menu.GetComponentsInChildren<Button>().Single(button => button.name == "Lobby").onClick.Invoke();
                yield return new WaitForSecondsRealtime(.8f);
            }
            finally
            {
#if UNITY_EDITOR
                SceneManager.sceneLoaded -= UseClientLobby;
#endif
            }
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneNavigation.LobbyScene));
            Assert.That(Object.FindObjectOfType<RoomBrowserView>(), Is.Not.Null);
            Assert.That(Object.FindObjectOfType<LobbyHudView>().PlayerCountText, Is.EqualTo("0 / 4"));
            Assert.That(Object.FindObjectOfType<Tilemap>(), Is.Not.Null);
            Assert.That(Object.FindObjectOfType<BattleCombatController>(), Is.Null);
            Object.FindObjectOfType<LobbyHudView>().RequestExit();
            yield return new WaitForSecondsRealtime(.5f);
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneNavigation.StartMenuScene));
            Assert.That(Object.FindObjectOfType<RoomBrowserView>(), Is.Null);
            LogAssert.NoUnexpectedReceived();
        }

#if UNITY_EDITOR
        private static void UseClientLobby(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == SceneNavigation.LobbyScene)
            {
                var manager = GameObject.Find("LobbyNetworkRoot").GetComponent("DogfightNetworkManager");
                var settings = new UnityEditor.SerializedObject(manager);
                settings.FindProperty("serverOnlyInEditor").boolValue = false;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
        }
#endif
    }
}
