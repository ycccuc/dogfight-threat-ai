using System;
using UnityEngine;
using UnityEngine.UI;

namespace DogfightThreatAI.UI
{
    public sealed class RoomBrowserView : MonoBehaviour
    {
        [SerializeField] private InputField searchInput;
        [SerializeField] private Button refreshButton;
        [SerializeField] private Button joinButton;
        [SerializeField] private Text status;
        [SerializeField] private ScrollRect roomList;
        [SerializeField] private RoomBrowserRowView rowPrefab;
        [SerializeField] private Button settingsButton;
        [SerializeField] private GameObject connectionSettings;
        [SerializeField] private InputField addressInput;
        [SerializeField] private Button applyButton;
        [SerializeField] private Button directButton;
        [SerializeField] private Button hostButton;
        [SerializeField] private Button createButton;
        [SerializeField] private RoomFormView roomForm;
        private Button watchButton;

        public string Search => searchInput.text.Trim();
        public string Address => addressInput.text.Trim();
        public bool IsBrowsing => isActiveAndEnabled && !roomForm.gameObject.activeSelf && !connectionSettings.activeSelf;

        public void Bind(Action onSearch, Action onRefresh, Action onJoin, Action onWatch,
            Action onApply, Action onDirect, Action onHost, Action<string, string, bool> onCreate)
        {
            watchButton = Instantiate(joinButton, joinButton.transform.parent);
            watchButton.name = "Watch room";
            watchButton.transform.SetSiblingIndex(joinButton.transform.GetSiblingIndex());
            watchButton.onClick = new Button.ButtonClickedEvent();
            watchButton.onClick.AddListener(() => onWatch());
            watchButton.GetComponentInChildren<Text>().text = "旁观";
            joinButton.GetComponentInChildren<Text>().text = "加入";
            var join = (RectTransform)joinButton.transform;
            var watch = (RectTransform)watchButton.transform;
            float half = (join.sizeDelta.x - 8f) * .5f;
            watch.sizeDelta = join.sizeDelta = new Vector2(half, join.sizeDelta.y);
            float shift = (half + 8f) * .5f;
            watch.anchoredPosition -= new Vector2(shift, 0f);
            join.anchoredPosition += new Vector2(shift, 0f);
            searchInput.onValueChanged.AddListener(_ => onSearch());
            refreshButton.onClick.AddListener(() => onRefresh());
            joinButton.onClick.AddListener(() => onJoin());
            settingsButton.onClick.AddListener(() => connectionSettings.SetActive(!connectionSettings.activeSelf));
            applyButton.onClick.AddListener(() => onApply());
            directButton.onClick.AddListener(() => onDirect());
            hostButton.onClick.AddListener(() => onHost());
            createButton.onClick.AddListener(() => roomForm.Open("创建房间", true, onCreate));
        }

        public void ClearRows()
        {
            foreach (Transform row in roomList.content)
            {
                row.gameObject.SetActive(false);
                Destroy(row.gameObject);
            }
            roomList.verticalNormalizedPosition = 1f;
        }

        public RoomBrowserRowView AddRow(string id, string name, string count, string stage, Action select)
        {
            RoomBrowserRowView row = Instantiate(rowPrefab, roomList.content);
            row.Bind(id, name, count, stage, select);
            return row;
        }

        public void SetStatus(string message)
        {
            status.text = message;
        }

        public void AskRoomPassword(bool watching, Action<string> onSubmit)
        {
            roomForm.Open(watching ? "旁观密码房间" : "加入密码房间", false,
                (_, password, __) => onSubmit(password));
        }

        public void CloseRoomForm() => roomForm.Close();

        public void SetActions(bool available, bool canJoin, bool canWatch, bool canCreate)
        {
            refreshButton.interactable = available;
            applyButton.interactable = available;
            directButton.interactable = available;
            hostButton.interactable = available;
            joinButton.interactable = available && canJoin;
            watchButton.interactable = available && canWatch;
            createButton.interactable = available && canCreate;
            roomForm.SetBusy(!available);
        }
    }
}
