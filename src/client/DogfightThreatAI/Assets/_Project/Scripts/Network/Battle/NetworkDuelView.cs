using System;
using DogfightThreatAI.UI.Battle;
using Mirror;
using UnityEngine;

/// <summary>自由对战的客户端 HUD 与观战视角。</summary>
internal sealed class NetworkDuelView
{
    private readonly NetworkBattleHud hud;
    private readonly BattleSpectatorCamera camera;
    private readonly Func<bool> chatBlocksInput;

    public bool BlocksInput => hud != null && hud.BlocksInput;

    public NetworkDuelView(int capacity, Action leave, Func<bool> chatBlocksInput)
    {
        this.chatBlocksInput = chatBlocksInput;
        var root = new GameObject("Network battle HUD", typeof(RectTransform));
        hud = root.AddComponent<NetworkBattleHud>();
        hud.Build(leave, chatBlocksInput);
        camera = new BattleSpectatorCamera(capacity);
    }

    public void Present(NetworkRoundPhase phase, BattleNetworkPlayer local, int maxHealth,
        int aliveCount, int seconds, int winner, float returnProgress)
    {
        var manager = NetworkManager.singleton as DogfightNetworkManager;
        bool watch = manager != null && manager.IsSpectating;
        bool canWatch = phase == NetworkRoundPhase.Fighting && watch;
        int direction = canWatch && Application.isFocused && !hud.BlocksInput && !chatBlocksInput()
            ? BattleSpectatorCamera.ReadDirection() : 0;
        var viewpoint = camera.Present(local, canWatch, direction);
        hud.Present((int)phase, viewpoint != null ? viewpoint.Health : -1, maxHealth,
            aliveCount, seconds, winner, local != null ? local.Seat : 0,
            canWatch ? camera.Label(aliveCount, true) : null);
        if (phase == NetworkRoundPhase.Finished)
        {
            hud.PresentReturnTransition(returnProgress);
        }
    }

    public void Dispose()
    {
        if (hud != null)
        {
            UnityEngine.Object.Destroy(hud.gameObject);
        }
    }
}
