using DogfightThreatAI.UI;
using Mirror;
using UnityEngine;
using UnityEngine.UI;

public sealed class LobbyReadyPanel : MonoBehaviour
{
    [SerializeField] private GameObject panel;
    [SerializeField] private Button readyButton;
    [SerializeField] private Text buttonText;
    [SerializeField] private Text countText;
    [SerializeField] private AircraftPickerView aircraftPicker;

    private int displayedAircraft = -1;
    private bool displayedReady;

    private void Start()
    {
        if (panel == null || readyButton == null ||
            buttonText == null || countText == null)
        {
            Debug.LogError("请补齐准备面板的四个引用。", this);
            enabled = false;
            return;
        }

        readyButton.onClick.AddListener(ToggleReady);
        if (aircraftPicker != null)
        {
            aircraftPicker.Bind(CycleAircraft);
        }
    }

    private void Update()
    {
        LobbyNetworkPlayer localPlayer = GetLocalPlayer();

        // 只有本机玩家生成完成后，才显示准备面板。
        panel.SetActive(localPlayer != null);

        if (localPlayer == null)
        {
            displayedAircraft = -1;
            return;
        }

        buttonText.text =
            localPlayer.ReadyToStart ? "取消准备" : "准备";

        var manager = NetworkManager.singleton as DogfightNetworkManager;
        var catalog = manager != null ? manager.AircraftAppearances : null;
        if (aircraftPicker != null && catalog != null &&
            (displayedAircraft != localPlayer.AircraftId || displayedReady != localPlayer.ReadyToStart))
        {
            displayedAircraft = localPlayer.AircraftId;
            displayedReady = localPlayer.ReadyToStart;
            var entry = catalog.Find(localPlayer.AircraftId);
            aircraftPicker.Present(entry?.Sprite, entry?.DisplayName ?? "默认机型",
                displayedReady, catalog.Entries.Count > 1);
        }
        SessionStateMessage state = manager != null ? manager.ClientSession : default;
        string role = state.IsRoomOwner ? "房主" : "队员";
        string message = $"{role} · 已准备：{state.ReadyCount} / {state.PlayerCount}";

        if (countText.text != message)
        {
            countText.text = message;
        }
    }

    private void CycleAircraft(int direction)
    {
        LobbyNetworkPlayer local = GetLocalPlayer();
        if (local == null || local.ReadyToStart ||
            !(NetworkManager.singleton is DogfightNetworkManager manager) ||
            manager.AircraftAppearances == null)
        {
            return;
        }

        var next = manager.AircraftAppearances.Cycle(local.AircraftId, direction);
        if (next != null && next.Id != local.AircraftId)
        {
            local.RequestAircraft(next.Id);
        }
    }

    private LobbyNetworkPlayer GetLocalPlayer()
    {
        if (!NetworkClient.isConnected ||
            NetworkClient.localPlayer == null)
        {
            return null;
        }

        return NetworkClient.localPlayer
            .GetComponent<LobbyNetworkPlayer>();
    }

    private void ToggleReady()
    {
        LobbyNetworkPlayer localPlayer = GetLocalPlayer();

        if (localPlayer == null)
        {
            return;
        }

        localPlayer.RequestToggleReady();
    }

    private void OnDestroy()
    {
        if (readyButton != null)
        {
            readyButton.onClick.RemoveListener(ToggleReady);
        }
    }
}
