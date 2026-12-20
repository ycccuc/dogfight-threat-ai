using UnityEngine;
using UnityEngine.EventSystems;

namespace DogfightThreatAI.Gameplay.InputSource
{
    /// <summary>渲染帧缓存短按，固定步消费；暂停、失焦后必须松开才可再次射击。</summary>
    public sealed class WeaponInputSource : MonoBehaviour
    {
        bool _held, _pending, _requireRelease, _focused = true;
        bool _mouseAimed;
        int _focusFrame = -1;

        public bool Blocked
        {
            get; set;
        }

        // 采样射击按键，并把短按缓存到固定步。
        void Update()
        {
            bool blocked = Blocked || Time.timeScale <= 0 || !_focused || !Application.isFocused;
            bool mouseHeld = UnityEngine.Input.GetMouseButton(0);
            bool mousePressed = UnityEngine.Input.GetMouseButtonDown(0);
            bool pointerOverUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (blocked || !mouseHeld || pointerOverUi || Time.frameCount == _focusFrame)
            {
                _mouseAimed = false;
            }
            else if (mousePressed)
            {
                _mouseAimed = true;
            }
            bool held = UnityEngine.Input.GetKey(KeyCode.J) || (_mouseAimed && mouseHeld);
            bool pressed = UnityEngine.Input.GetKeyDown(KeyCode.J) || (_mouseAimed && mousePressed);
            Capture(held, pressed, blocked);
        }

        // 更新持续射击和短按状态，处理暂停与松键门控。
        public void Capture(bool held, bool pressed, bool blocked)
        {
            if (blocked)
            {
                _pending = _held = false;
                _requireRelease = held;
                return;
            }
            if (!held && !pressed)
            {
                _requireRelease = false;
            }
            _held = held && !_requireRelease;
            _pending |= pressed && !_requireRelease;
        }

        // 消费本步射击请求，避免一次短按被重复使用。
        public bool Consume()
        {
            bool intent = !Blocked && _focused && !_requireRelease && (_held || _pending);
            _pending = false;
            return intent;
        }

        // 失焦时取消射击，并要求恢复后先松开射击键。
        void OnApplicationFocus(bool focused)
        {
            _focused = focused;
            _focusFrame = Time.frameCount;
            _mouseAimed = false;
            if (!focused)
            {
                _held = _pending = false;
                _requireRelease = true;
            }
        }

        // 清理射击缓存，防止重新启用时沿用旧请求。
        void OnDisable()
        {
            _held = _pending = false;
            _mouseAimed = false;
            _requireRelease = true;
        }
    }
}
