using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DogfightThreatAI.UI
{
    public sealed class RoomFormView : MonoBehaviour
    {
        [SerializeField] private Text title;
        [SerializeField] private InputField roomName;
        [SerializeField] private InputField password;
        [SerializeField] private Text passwordHint;
        [SerializeField] private Button confirm;
        [SerializeField] private Button cancel;
        private Action<string, string, bool> submit;
        private Button spectatorOption;
        private Text spectatorLabel;
        private bool allowSpectators;

        private void Awake()
        {
            spectatorOption = Instantiate(cancel, cancel.transform.parent);
            spectatorOption.name = "Allow room spectators";
            var rect = (RectTransform)spectatorOption.transform;
            rect.anchoredPosition = new Vector2(-205, rect.anchoredPosition.y);
            rect.sizeDelta = new Vector2(324, rect.sizeDelta.y);
            spectatorLabel = spectatorOption.GetComponentInChildren<Text>();
            spectatorOption.onClick = new Button.ButtonClickedEvent();
            spectatorOption.onClick.AddListener(() =>
            {
                allowSpectators = !allowSpectators;
                PresentSpectatorOption();
            });
            confirm.onClick.AddListener(() => submit?.Invoke(roomName.text.Trim(), password.text, allowSpectators));
            cancel.onClick.AddListener(Close);
        }

        public void Open(string heading, bool creating, Action<string, string, bool> onSubmit)
        {
            submit = onSubmit;
            title.text = heading;
            roomName.SetTextWithoutNotify(string.Empty);
            roomName.gameObject.SetActive(creating);
            password.SetTextWithoutNotify(string.Empty);
            passwordHint.text = creating ? "密码（留空为公开房间）" : "请输入房间密码";
            gameObject.SetActive(true);
            allowSpectators = false;
            spectatorOption.gameObject.SetActive(creating);
            PresentSpectatorOption();
            var first = creating ? roomName : password;
            EventSystem.current?.SetSelectedGameObject(first.gameObject);
            first.ActivateInputField();
        }

        public void SetBusy(bool busy)
        {
            roomName.interactable = password.interactable = confirm.interactable = cancel.interactable = !busy;
            if (spectatorOption != null)
            {
                spectatorOption.interactable = !busy;
            }
        }

        private void PresentSpectatorOption() =>
            spectatorLabel.text = allowSpectators ? "允许旁观 · 已开启" : "旁观已关闭 · 点击开启";

        public void Close()
        {
            submit = null;
            password.SetTextWithoutNotify(string.Empty);
            gameObject.SetActive(false);
        }
    }
}
