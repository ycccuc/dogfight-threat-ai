using DogfightThreatAI.Gameplay.Adapters;
using DogfightThreatAI.Core.Combat;
using DogfightThreatAI.Gameplay.Config;
using DogfightThreatAI.Gameplay.InputSource;
using DogfightThreatAI.UI;
using DogfightThreatAI.UI.Battle;
using DogfightThreatAI.UI.Navigation;
using UnityEngine;

namespace DogfightThreatAI.Gameplay.Combat
{
    /// <summary>把 Unity 飞行、关卡配置和本地 HUD 接到纯 C# 任务。</summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class PatrolMissionController : MonoBehaviour
    {
        enum Screen
        {
            Briefing,
            Flight,
            Pause,
            Result,
            Loading
        }

        [SerializeField] PlayerController player;
        [SerializeField] PatrolMissionLayout layout;
        [SerializeField] AircraftAppearanceCatalog aircraftAppearances;
        [SerializeField] AircraftPickerView aircraftPickerPrefab;

        // 仅把选机结果交给下一次重新加载的任务。
        static byte? pendingRetryAircraft;
        byte? selectedAircraft;
        AircraftPickerView aircraftPicker;

        PatrolMission mission;
        WeaponInputSource weaponInput;
        AircraftHitbox playerHitbox;
        LocalPatrolView view;
        float allowFireAt;
        readonly LocalPause pause = new LocalPause();
        Screen screen;

        public PatrolMission Mission => mission;
        public bool IsFlying => screen == Screen.Flight;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetRetrySelection()
        {
            pendingRetryAircraft = null;
        }

        void Awake()
        {
            byte? retryAircraft = pendingRetryAircraft;
            pendingRetryAircraft = null;
            if (player == null || !player.IsInitialized || !player.ArenaBounds.HasValue ||
                layout == null || !layout.IsConfigured)
            {
                Debug.LogError("河谷清剿场景缺少机型、边界、武器或巡逻区配置。", this);
                enabled = false;
                return;
            }

            var arena = player.ArenaBounds.Value;
            mission = layout.CreateMission(arena);
            weaponInput = player.gameObject.AddComponent<WeaponInputSource>();
            weaponInput.Blocked = true;
            playerHitbox = player.GetComponent<AircraftHitbox>();
            view = new LocalPatrolView(transform, player, layout, mission, Retry, ReturnToMenu);
            screen = Screen.Briefing;
            pause.SetPaused(true);
            SetupAircraftPicker(retryAircraft);
            view.Hud.ShowBriefing(mission.EnemyCount, Deploy);
        }

        void SetupAircraftPicker(byte? retryAircraft)
        {
            if (aircraftAppearances == null || aircraftPickerPrefab == null)
            {
                return;
            }

            var initial = retryAircraft.HasValue ? aircraftAppearances.Find(retryAircraft.Value) : null;
            initial = initial ?? aircraftAppearances.First;
            if (initial == null)
            {
                return;
            }

            aircraftPicker = view.Hud.AddBriefingPicker(aircraftPickerPrefab);
            aircraftPicker.Bind(CycleAircraft);
            ChooseAircraft(initial);
        }

        void CycleAircraft(int direction)
        {
            if (screen != Screen.Briefing || !selectedAircraft.HasValue)
            {
                return;
            }

            var next = aircraftAppearances.Cycle(selectedAircraft.Value, direction);
            if (next != null)
            {
                ChooseAircraft(next);
            }
        }

        void ChooseAircraft(AircraftAppearanceCatalog.Entry entry)
        {
            selectedAircraft = entry.Id;
            player.SetAppearance(entry.Sprite);
            aircraftPicker.Present(entry.Sprite, entry.DisplayName, false, aircraftAppearances.Entries.Count > 1);
        }

        public void Deploy()
        {
            if (screen != Screen.Briefing && screen != Screen.Pause)
            {
                return;
            }
            screen = Screen.Flight;
            allowFireAt = Time.unscaledTime + .22f;
            pause.Reset();
            view.Hud.ShowFlight();
            view.RefreshHud();
        }

        public void Pause()
        {
            if (screen != Screen.Flight)
            {
                return;
            }
            screen = Screen.Pause;
            weaponInput.Blocked = true;
            pause.SetPaused(true);
            view.RefreshHud();
            view.Hud.ShowPause(Deploy);
        }

        public void Retry() => Load(gameObject.scene.path, selectedAircraft);
        public void ReturnToMenu() => Load(SceneNavigation.StartMenuScenePath);

        void Load(string path, byte? retryAircraft = null)
        {
            if (screen == Screen.Loading)
            {
                return;
            }
            if (SceneNavigation.LoadSingleAsync(path) == null)
            {
                return;
            }
            screen = Screen.Loading;
            pendingRetryAircraft = retryAircraft;
            player.enabled = false;
            weaponInput.Blocked = true;
        }

        void FixedUpdate()
        {
            if (!IsFlying)
            {
                return;
            }
            float radius = playerHitbox != null ? playerHitbox.WorldRadius : .42f;
            bool fire = Time.unscaledTime >= allowFireAt && weaponInput.Consume();
            mission.Tick(Time.fixedDeltaTime, new AircraftCombatFrame(
                player.PreviousState, player.State, radius, fire));
            view.AfterStep();

            if (mission.Outcome != MissionOutcome.Active)
            {
                screen = Screen.Result;
                player.enabled = false;
                weaponInput.Blocked = true;
                pause.SetPaused(true);
                view.ShowResult();
            }
        }

        void Update()
        {
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
            {
                if (screen == Screen.Pause)
                {
                    Deploy();
                }
                else
                {
                    Pause();
                }
            }
            if (!IsFlying)
            {
                return;
            }
            if (UnityEngine.Input.GetKeyDown(KeyCode.Tab))
            {
                view.Hud.ToggleChart();
            }
            weaponInput.Blocked = Time.unscaledTime < allowFireAt;
            view.Render();
        }

        void LateUpdate() => view?.LateRender();

        void OnDestroy()
        {
            if (mission != null && screen != Screen.Loading)
            {
                pause.Reset();
            }
        }
    }
}
