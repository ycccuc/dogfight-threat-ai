using UnityEngine;

namespace DogfightThreatAI.Gameplay.Adapters
{
    /// <summary>固定步之间的显示进度。联机远端快照仍按服务器时间插值。</summary>
    public static class SimulationTime
    {
        public static float Interpolation(float fallback = 1f) => Time.fixedDeltaTime > 0f
            ? Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime)
            : fallback;
    }

    /// <summary>仅供本地对局使用。重复打开子页面时保留第一次暂停前的速度。</summary>
    internal sealed class LocalPause
    {
        float? resumeScale;

        public void SetPaused(bool paused)
        {
            if (paused && !resumeScale.HasValue)
            {
                resumeScale = Time.timeScale;
                Time.timeScale = 0f;
            }
            else if (!paused && resumeScale.HasValue)
            {
                Time.timeScale = resumeScale.Value;
                resumeScale = null;
            }
        }

        public void Reset()
        {
            resumeScale = null;
            Time.timeScale = 1f;
        }
    }
}
