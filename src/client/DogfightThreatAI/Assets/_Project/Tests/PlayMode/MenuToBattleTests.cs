using System.Collections;
using System.Linq;
using System.Reflection;
using DogfightThreatAI.Core.Combat;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Math;
using DogfightThreatAI.Gameplay;
using DogfightThreatAI.Gameplay.Combat;
using DogfightThreatAI.Gameplay.Config;
using DogfightThreatAI.Gameplay.InputSource;
using DogfightThreatAI.Gameplay.View;
using DogfightThreatAI.Gameplay.World;
using DogfightThreatAI.UI.Menu;
using DogfightThreatAI.UI;
using DogfightThreatAI.UI.Battle;
using DogfightThreatAI.UI.Navigation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;
using UnityEngine.UI;

namespace DogfightThreatAI.Tests.Menu
{
    public sealed class MenuToBattleTests
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest]
        public IEnumerator CoopPatrolAircraftSizeMatchesSoloWithHudScaling()
        {
            yield return SceneManager.LoadSceneAsync(SceneNavigation.PatrolMissionScene, LoadSceneMode.Single);
            var controller = Object.FindObjectOfType<PatrolMissionController>();
            var layout = (PatrolMissionLayout)typeof(PatrolMissionController).GetField("layout", Private).GetValue(controller);
            var solo = GameObject.Find("Patrol aircraft 1").GetComponent<SpriteRenderer>();
            var match = new GameObject("Coop scale test");
            var map = Object.FindObjectOfType<BattleMapView>().Map;
            var player = Object.FindObjectOfType<PlayerController>();
            Assert.That(player.ArenaBounds, Is.EqualTo(map.Arena));
            var view = new NetworkPatrolView(match.transform, layout, map.Arena, controller.Mission.PlayerCount, () => { });
            yield return null;

            var canvas = match.GetComponentInChildren<Canvas>();
            var remote = match.GetComponentsInChildren<SpriteRenderer>(true)
                .Single(renderer => renderer.name == "Remote patrol 1");
            var effects = match.GetComponentInChildren<PatrolMissionEffects>();
            Assert.That(effects.GetComponentInParent<Canvas>(), Is.Null);
            Assert.That(remote.sprite, Is.SameAs(solo.sprite));
            // Simulate the HUD scale of a higher-resolution Game view.
            canvas.transform.localScale = Vector3.one * 2f;
            Assert.That(remote.transform.lossyScale.x,
                Is.EqualTo(solo.transform.lossyScale.x).Within(.001f));
            Assert.That(remote.transform.lossyScale.y,
                Is.EqualTo(solo.transform.lossyScale.y).Within(.001f));
            Assert.That(remote.GetComponentInParent<Canvas>(), Is.Null);
            view.Dispose();
            Object.Destroy(match);
        }

        [UnityTest]
        public IEnumerator SoloMissionCanDeployWinRetryLoseAndReturnToMenu()
        {
            Time.timeScale = 1;
            yield return SceneManager.LoadSceneAsync(SceneNavigation.StartMenuScene, LoadSceneMode.Single);
            var menu = Object.FindObjectOfType<MainMenuController>();
            Assert.That(menu, Is.Not.Null);
            Assert.That(menu.Phase, Is.EqualTo(MainMenuController.MenuPhase.AwaitInput));
            yield return new WaitForSecondsRealtime(.6f);
            Assert.That(
                SceneManager.GetActiveScene().name,
                Is.EqualTo(SceneNavigation.StartMenuScene),
                "Splash must wait for user input");
            Assert.That(Object.FindObjectOfType<PlayerController>(), Is.Null);

            menu.RevealMenu();
            yield return new WaitForSecondsRealtime(1.15f);
            Assert.That(menu.Phase, Is.EqualTo(MainMenuController.MenuPhase.Menu));
            var start = menu.GetComponentsInChildren<Button>().Single(button => button.name == "StartGame");
            Assert.That(start.IsInteractable(), Is.True);
            // Invoke the real Button pointer event, including its scene-bound menu action.
            ExecuteEvents.Execute(start.gameObject,
                new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left },
                ExecuteEvents.pointerClickHandler);
            float deadline = Time.realtimeSinceStartup + 15f;
            while (SceneManager.GetActiveScene().name != SceneNavigation.PatrolMissionScene && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneNavigation.PatrolMissionScene));
            yield return null;

            Assert.That(Object.FindObjectOfType<MainMenuController>(), Is.Null, "Menu overlay must be unloaded");
            AssertRiverValleyMap();
            var controller = Object.FindObjectsOfType<PatrolMissionController>().Single();
            var hud = Object.FindObjectOfType<PatrolMissionHud>();
            var mission = controller.Mission;
            var effects = controller.GetComponent<PatrolMissionEffects>();
            var labels = effects.GetComponentsInChildren<TextMesh>();
            Assert.That(labels.Length, Is.EqualTo(3));
            Assert.That(labels.All(label => label.text == "侦察记录"), Is.True);
            Assert.That(labels[0].GetComponent<MeshRenderer>().bounds.size.y, Is.GreaterThan(.15f));
            Assert.That(mission.EnemyCount, Is.EqualTo(6));
            Assert.That(mission.SectorCount, Is.EqualTo(3));
            Assert.That(Time.timeScale, Is.Zero);
            var player = Object.FindObjectsOfType<PlayerController>().Single();
            Assert.That(player.isActiveAndEnabled, Is.True);
            Assert.That(player.Ship, Is.Not.Null);
            var baseShip = player.Ship;
            var picker = hud.GetComponentInChildren<AircraftPickerView>();
            Assert.That(picker, Is.Not.Null);
            var preview = picker.transform.Find("Preview").GetComponent<Image>();
            Assert.That(preview.sprite.name, Is.EqualTo("ship_0000"));
            Click(picker.transform.Find("PreviousAircraft").GetComponent<Button>());
            Assert.That(preview.sprite.name, Is.EqualTo("ship_0017"));
            Sprite selectedSprite = preview.sprite;
            yield return null;
            Assert.That(player.GetComponentInChildren<SpriteRenderer>().sprite, Is.SameAs(selectedSprite));
            Assert.That(player.Ship, Is.SameAs(baseShip));
            Assert.That(Camera.main, Is.Not.Null);
            Assert.That(Camera.main.GetComponent<CameraFollow>().isActiveAndEnabled, Is.True);
            var input = player.gameObject.AddComponent<IntegrationFlightInput>();
            typeof(PlayerController).GetField("inputSource", Private).SetValue(player, input);
            var initialEnemy = mission.EnemyFrame(0).Current.Position;
            Click(hud.GetComponentsInChildren<Button>().Single(button => button.name == "Primary action"));
            Assert.That(picker.gameObject.activeInHierarchy, Is.False);
            Vector3 initial = player.transform.position;
            yield return new WaitForSeconds(.6f);
            Assert.That(Vector3.Distance(initial, player.transform.position), Is.GreaterThan(.05f),
                "Flight simulation must continue after leaving the menu");

            Assert.That((mission.EnemyFrame(0).Current.Position - initialEnemy).Magnitude, Is.GreaterThan(.1f));
            var keyboard = player.GetComponent<KeyboardInputSource>();
            var boost = (PlayerBoostModel)typeof(KeyboardInputSource).GetField("_boost", Private).GetValue(keyboard);
            boost.Step(true, false, .02f, 9f);
            yield return null;
            Assert.That(player.GetComponentsInChildren<LineRenderer>()
                .Any(line => line.name == "PlayerPropulsionTrail" && line.enabled), Is.True);
            var orders = hud.GetComponentsInChildren<CanvasGroup>().Single(group => group.name == "Orders");
            Assert.That(orders.alpha, Is.EqualTo(1f));
            hud.PresentIntro(8f);
            Assert.That(orders.gameObject.activeSelf, Is.False);
            SetAircraftState(player, FlightState.At(new Vec2(0, 16)));
            yield return new WaitForSeconds(.1f);
            Assert.That(mission.CollectedCount, Is.EqualTo(1));
            Assert.That(effects.GetComponentsInChildren<TextMesh>().Length, Is.EqualTo(2));
            Assert.That(hud.GetComponentsInChildren<Text>().Any(label =>
                label.text == "已拾取  河口侦察记录  1/3"), Is.True);
            controller.Pause();
            Assert.That(Time.timeScale, Is.Zero);
            Click(hud.GetComponentsInChildren<Button>().Single(button => button.name == "Toggle collection"));
            Assert.That(hud.GetComponentsInChildren<Text>().Any(label => label.text == "河口侦察记录  ·  已拾取"), Is.True);
            Click(hud.GetComponentsInChildren<Button>().Single(button => button.name == "Toggle objectives"));
            Assert.That(hud.GetComponentsInChildren<Text>().Any(label => label.name == "Patrol progress"), Is.False);
            Click(hud.GetComponentsInChildren<Button>().Single(button => button.name == "Primary action"));
            for (int enemy = 0; enemy < mission.EnemyCount; enemy++)
            {
                mission.Combat.Forfeit(enemy + 2);
            }
            yield return new WaitForSecondsRealtime(.15f);
            Assert.That(mission.Outcome, Is.EqualTo(MissionOutcome.Victory));
            Assert.That(hud.GetComponentsInChildren<Text>().Any(label => label.text == "任务完成"), Is.True);
            Click(hud.GetComponentsInChildren<Button>().Single(button => button.name == "Retry mission"));
            deadline = Time.realtimeSinceStartup + 15f;
            while (controller != null && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            controller = Object.FindObjectsOfType<PatrolMissionController>().Single();
            hud = Object.FindObjectOfType<PatrolMissionHud>();
            Assert.That(controller.Mission, Is.Not.SameAs(mission));
            Assert.That(controller.Mission.EnemiesRemaining, Is.EqualTo(6));
            Assert.That(controller.Mission.CollectedCount, Is.Zero);
            Assert.That(controller.Mission.Combat.Health(PatrolMission.PlayerSeat), Is.EqualTo(5));
            Assert.That(Time.timeScale, Is.Zero);
            picker = hud.GetComponentInChildren<AircraftPickerView>();
            Assert.That(picker.transform.Find("Preview").GetComponent<Image>().sprite, Is.SameAs(selectedSprite));
            yield return null;
            Assert.That(Object.FindObjectOfType<PlayerController>().GetComponentInChildren<SpriteRenderer>().sprite,
                Is.SameAs(selectedSprite));
            Click(hud.GetComponentsInChildren<Button>().Single(button => button.name == "Primary action"));
            controller.Mission.Combat.Forfeit(PatrolMission.PlayerSeat);
            yield return new WaitForSecondsRealtime(.15f);
            Assert.That(controller.Mission.Outcome, Is.EqualTo(MissionOutcome.Defeat));
            Assert.That(hud.GetComponentsInChildren<Text>().Any(label => label.text == "任务失败"), Is.True);
            Click(hud.GetComponentsInChildren<Button>().Single(button => button.name == "Return to main menu"));
            yield return WaitForScene(SceneNavigation.StartMenuScene);
            Assert.That(Object.FindObjectOfType<PlayerController>(), Is.Null);
            Assert.That(Object.FindObjectOfType<BattleMapView>(), Is.Null);
            menu = Object.FindObjectOfType<MainMenuController>();
            Assert.That(menu.Phase, Is.EqualTo(MainMenuController.MenuPhase.AwaitInput));
            Assert.That(Time.timeScale, Is.EqualTo(1f));
        }

        [UnityTest]
        public IEnumerator ReturningToMenuAndReenteringKeepsRiverValleyAndResetsDamagedBattle()
        {
            Time.timeScale = 1f;
            yield return SceneManager.LoadSceneAsync(SceneNavigation.GameScene, LoadSceneMode.Single);
            Time.timeScale = 0f;

            var firstBattle = AssertSingleBattle();
            var firstMap = AssertRiverValleyMap();
            var mapAsset = firstMap.Map;
            var firstPlayer = firstBattle.Player;
            var firstEnemy = firstBattle.Enemy;
            AssertFreshBattle(firstBattle);

            // Resolve a real enemy round, then spend a dash on the player's actual boost model.
            // Pausing makes the fixture independent of attack timing and physical keyboard input.
            var enemyState = FlightState.At(firstPlayer.State.Position + Vec2.Right * 3, Mathf.PI);
            SetAircraftState(firstEnemy, enemyState);
            var sim = firstBattle.Simulation;
            sim.Tick(.02f, firstPlayer.State, firstPlayer.State, enemyState, enemyState, .5f, .5f, false, true);
            sim.Tick(.08f, firstPlayer.State, firstPlayer.State, enemyState, enemyState, .5f, .5f, false, false);
            Assert.That(firstBattle.Status.PlayerHealth, Is.EqualTo(4));
            Assert.That(firstBattle.Status.HitSequence, Is.EqualTo(1));
            Assert.That(firstBattle.Status.InvulnerabilityRemaining, Is.GreaterThan(0f));
            var keyboard = firstPlayer.GetComponent<KeyboardInputSource>();
            var boost = (PlayerBoostModel)typeof(KeyboardInputSource).GetField("_boost", Private).GetValue(keyboard);
            boost.Step(true, false, .02f, 9f);
            Assert.That(keyboard.Energy, Is.EqualTo(35f).Within(.001f));
            Assert.That(keyboard.DashCooldownRemaining, Is.GreaterThan(0f));

            var navigation = Object.FindObjectsOfType<SceneNavigation>().Single();
            Object.FindObjectOfType<BattleMenuView>().OpenPause();
            Click(navigation.GetComponentsInChildren<Button>().Single(button => button.name == "ReturnToMainMenu"));
            yield return WaitForScene(SceneNavigation.StartMenuScene);
            Assert.That(Time.timeScale, Is.EqualTo(1f), "Returning from a paused battle must restore the menu clock");
            Assert.That(Object.FindObjectsOfType<PlayerController>(), Is.Empty);
            Assert.That(Object.FindObjectsOfType<ChaseAiInputSource>(), Is.Empty);
            Assert.That(Object.FindObjectsOfType<BattleCombatController>(), Is.Empty);
            Assert.That(Object.FindObjectsOfType<BattleMapView>(), Is.Empty);
            Assert.That(firstBattle == null && firstPlayer == null && firstEnemy == null && firstMap == null, Is.True,
                "Returning must unload every instance from the previous battle");

            yield return SceneManager.LoadSceneAsync(SceneNavigation.GameScene, LoadSceneMode.Single);
            Time.timeScale = 0f;
            var freshBattle = AssertSingleBattle();
            var freshMap = AssertRiverValleyMap();
            Assert.That(freshMap.Map, Is.SameAs(mapAsset), "Reentry must keep the authored river-valley map asset");
            AssertFreshBattle(freshBattle);
            Assert.That(Object.FindObjectOfType<MainMenuController>(), Is.Null);
            Assert.That(Object.FindObjectsOfType<SceneNavigation>().Length, Is.EqualTo(1));
            LogAssert.NoUnexpectedReceived();
        }

        static IEnumerator WaitForScene(string sceneName)
        {
            float deadline = Time.realtimeSinceStartup + 15f;
            while (SceneManager.GetActiveScene().name != sceneName && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(sceneName));
            yield return null;
        }

        static void Click(Button button)
        {
            Assert.That(button.IsInteractable(), Is.True);
            Assert.That(EventSystem.current, Is.Not.Null);
            ExecuteEvents.Execute(button.gameObject,
                new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left },
                ExecuteEvents.pointerClickHandler);
        }

        static BattleCombatController AssertSingleBattle()
        {
            var battles = Object.FindObjectsOfType<BattleCombatController>();
            Assert.That(battles.Length, Is.EqualTo(1), "Each game scene must have one combat authority");
            var battle = battles[0];
            Assert.That(Object.FindObjectsOfType<PlayerController>().Length, Is.EqualTo(2));
            Assert.That(battle.Player, Is.Not.Null);
            Assert.That(battle.Enemy, Is.Not.Null);
            Assert.That(battle.Enemy, Is.Not.SameAs(battle.Player));
            var enemies = Object.FindObjectsOfType<ChaseAiInputSource>();
            Assert.That(enemies.Length, Is.EqualTo(1));
            Assert.That(enemies[0].GetComponent<PlayerController>(), Is.SameAs(battle.Enemy));
            Assert.That(enemies[0].Target, Is.SameAs(battle.Player));
            Assert.That(battle.Player.gameObject.scene.name, Is.EqualTo(SceneNavigation.GameScene));
            Assert.That(battle.Enemy.gameObject.scene.name, Is.EqualTo(SceneNavigation.GameScene));
            return battle;
        }

        static BattleMapView AssertRiverValleyMap()
        {
            var maps = Object.FindObjectsOfType<BattleMapView>();
            Assert.That(maps.Length, Is.EqualTo(1));
            var map = maps[0];
            Assert.That(map.Map, Is.Not.Null);
            Assert.That(map.Map.IsValid, Is.True);
            Assert.That(map.Map.DisplayName, Is.EqualTo("河谷农田"));
            Assert.That(map.LoadedChunkCount, Is.GreaterThan(0));
            Assert.That(map.GetComponentsInChildren<Tilemap>().Any(chunk => chunk.GetUsedTilesCount() > 0), Is.True);
            Assert.That(Object.FindObjectOfType<DebugStarfield>(), Is.Null);
            return map;
        }

        static void AssertFreshBattle(BattleCombatController battle)
        {
            Assert.That(battle.Player.isActiveAndEnabled && battle.Enemy.isActiveAndEnabled, Is.True);
            Assert.That(battle.Status.MaxPlayerHealth, Is.EqualTo(5));
            Assert.That(battle.Status.PlayerHealth, Is.EqualTo(5), "A new battle must discard the previous hull damage");
            Assert.That(battle.Status.HitSequence, Is.EqualTo(0));
            Assert.That(battle.Status.InvulnerabilityRemaining, Is.EqualTo(0f));
            var keyboard = battle.Player.GetComponent<KeyboardInputSource>();
            Assert.That(keyboard, Is.Not.Null);
            Assert.That(keyboard.Energy, Is.EqualTo(60f).Within(.001f));
            Assert.That(keyboard.DashCooldownRemaining, Is.EqualTo(0f));
            Assert.That(keyboard.IsOverheated, Is.False);
            Assert.That(battle.Enemy.GetComponent<ChaseAiInputSource>().BoostEnergy, Is.EqualTo(60f).Within(.001f));
        }

        static void SetAircraftState(PlayerController aircraft, FlightState state)
        {
            typeof(PlayerController).GetField("_state", Private).SetValue(aircraft, state);
            typeof(PlayerController).GetField("_previous", Private).SetValue(aircraft, state);
            aircraft.GetComponent<Rigidbody2D>().position = new Vector2(state.Position.X, state.Position.Y);
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            var previous = SceneManager.GetActiveScene();
            var empty = SceneManager.CreateScene("Menu integration cleanup");
            SceneManager.SetActiveScene(empty);
            if (previous.IsValid() && previous.isLoaded)
            {
                yield return SceneManager.UnloadSceneAsync(previous);
            }
            Time.timeScale = 1;
        }
    }
}
