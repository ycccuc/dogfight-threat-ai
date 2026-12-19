using System;
using System.Collections.Generic;
using DogfightThreatAI.UI.Menu;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DogfightThreatAI.UI
{
    [DefaultExecutionOrder(-150)]
    public sealed class RoomChatView : MonoBehaviour
    {
        private const int HistoryCapacity = 24;
        private const int PreviewCapacity = 3;
        private const float PreviewHold = 8f;
        private const float PreviewFade = 2f;
        private readonly Queue<string> recent = new Queue<string>();
        private readonly Text[] previewLines = new Text[PreviewCapacity];
        private readonly CanvasGroup[] previewRows = new CanvasGroup[PreviewCapacity];
        private readonly float[] previewArrivals = new float[PreviewCapacity];
        private Func<bool> available;
        private Func<string, bool> send;
        private GameObject launcher;
        private GameObject preview;
        private GameObject panel;
        private RectTransform panelRect;
        private Text launcherLabel;
        private Text history;
        private Text status;
        private ScrollRect scroll;
        private InputField draft;
        private GameObject previousSelection;
        private int unread;
        private int closedFrame = -1;
        private int openedFrame = -1;
        private float nextSendAt;

        public bool BlocksGameplay => (panel != null && panel.activeSelf) || closedFrame == Time.frameCount;

        public void Build(int characterLimit, Func<bool> canChat, Func<string, bool> sendText)
        {
            available = canChat;
            send = sendText;
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            gameObject.AddComponent<GraphicRaycaster>();

            var ui = new MenuUi();
            var launcherBackground = MenuUi.Image("Chat launcher", transform,
                new Color32(20, 25, 23, 220), 0, 0, 216, 42).rectTransform;
            launcherBackground.anchorMin = launcherBackground.anchorMax = launcherBackground.pivot = Vector2.zero;
            launcherBackground.anchoredPosition = new Vector2(40, 143);
            launcher = launcherBackground.gameObject;
            var open = ui.Button("Open room chat", launcherBackground, "房间聊天  [Enter]", 18,
                0, 0, 216, 42, Open);
            launcherLabel = open.GetComponentInChildren<Text>();
            launcher.SetActive(false);

            var lowerLeft = MenuUi.Rect("Chat preview", transform, 0, 0, 516, 138);
            lowerLeft.anchorMin = lowerLeft.anchorMax = lowerLeft.pivot = Vector2.zero;
            lowerLeft.anchoredPosition = new Vector2(40, 189);
            preview = lowerLeft.gameObject;
            for (int i = 0; i < PreviewCapacity; i++)
            {
                var backdrop = MenuUi.Image($"Chat preview row {i + 1}", lowerLeft,
                    new Color32(20, 25, 23, 105), 0, 0, 516, 42).rectTransform;
                backdrop.anchorMin = backdrop.anchorMax = backdrop.pivot = Vector2.zero;
                backdrop.anchoredPosition = new Vector2(0, i * 46);
                var row = backdrop.gameObject.AddComponent<CanvasGroup>();
                row.blocksRaycasts = false;
                row.interactable = false;
                previewRows[i] = row;
                previewLines[i] = ui.Text($"Chat preview line {i + 1}", backdrop, "", 18, 9, 0, 498, 42);
                var outline = previewLines[i].gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0, 0, 0, .8f);
                outline.effectDistance = new Vector2(1, -1);
            }
            preview.SetActive(false);

            var card = MenuUi.Image("Chat panel", transform,
                new Color32(20, 25, 23, 225), 0, 0, 720, 282, true).rectTransform;
            panelRect = card;
            panel = card.gameObject;
            card.anchorMin = card.anchorMax = card.pivot = Vector2.zero;
            card.anchoredPosition = new Vector2(40, 143);
            ui.Text("Chat heading", card, "房间聊天", 23, 19, 7, 250, 38);
            var close = ui.Button("Close room chat", card, "收起", 17, 567, 7, 138, 38, Close);

            var viewport = MenuUi.Image("Chat viewport", card, new Color32(31, 39, 35, 255),
                16, 47, 688, 148, true).rectTransform;
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 32;
            history = ui.Text("Chat messages", viewport, "", 19, 10, 0, 658, 148);
            history.alignment = TextAnchor.UpperLeft;
            history.verticalOverflow = VerticalWrapMode.Overflow;
            scroll.content = history.rectTransform;

            var entry = MenuUi.Image("Chat message input", card, new Color32(43, 52, 47, 255),
                16, 205, 536, 42, true);
            var hint = ui.Text("Chat placeholder", entry.transform, "输入消息，Enter 发送", 19, 10, 0, 516, 42, MenuUi.Muted);
            var typed = ui.Text("Chat draft", entry.transform, "", 19, 10, 0, 516, 42);
            typed.horizontalOverflow = HorizontalWrapMode.Overflow;
            draft = entry.gameObject.AddComponent<InputField>();
            draft.targetGraphic = entry;
            draft.textComponent = typed;
            draft.placeholder = hint;
            draft.characterLimit = characterLimit;
            draft.lineType = InputField.LineType.SingleLine;
            draft.onEndEdit.AddListener(OnDraftEnded);
            var submit = ui.Button("Send room message", card, "发送", 20, 563, 205, 141, 42, Submit);
            status = ui.Text("Chat status", card, "", 16, 16, 250, 688, 26, MenuUi.Muted);
            MenuUi.Navigation(draft, submit, close);
            panel.SetActive(false);
        }

        public void AddMessage(int senderNumber, bool fromLocal, string text, bool spectator = false)
        {
            if (recent.Count == HistoryCapacity)
            {
                recent.Dequeue();
            }
            string sender = fromLocal ? "你" : spectator ? "旁观者" : $"队员 {senderNumber}";
            string line = $"{sender} · {text}";
            recent.Enqueue(line);
            for (int i = PreviewCapacity - 1; i > 0; i--)
            {
                previewLines[i].text = previewLines[i - 1].text;
                previewArrivals[i] = previewArrivals[i - 1];
            }
            previewLines[0].text = line;
            previewArrivals[0] = Time.unscaledTime;
            if (panel.activeSelf)
            {
                RefreshHistory(followNewest: scroll.verticalNormalizedPosition <= .015f);
            }
            else if (unread < HistoryCapacity)
            {
                unread++;
                launcherLabel.text = $"房间聊天  [Enter]   {unread}";
            }
        }

        private void Update()
        {
            if (available == null)
            {
                return;
            }
            bool canChat = available();
            launcher.SetActive(canChat && !panel.activeSelf);
            UpdatePreview(canChat && !panel.activeSelf);
            if (!canChat)
            {
                Close();
                return;
            }
            if (!Application.isFocused)
            {
                return;
            }
            if (panel.activeSelf)
            {
                if (string.IsNullOrEmpty(Input.compositionString) &&
                    (Input.GetKeyDown(KeyCode.Escape) || (Input.GetMouseButtonDown(0) &&
                     !RectTransformUtility.RectangleContainsScreenPoint(panelRect, Input.mousePosition))))
                {
                    Close();
                }
                else if (!draft.isFocused && EnterPressed())
                {
                    Submit();
                }
            }
            else if ((EnterPressed() || Input.GetKeyDown(KeyCode.T)) && EventSystem.current != null)
            {
                GameObject selected = EventSystem.current.currentSelectedGameObject;
                if (selected == null || !selected.TryGetComponent(out InputField other) || !other.isFocused)
                {
                    Open();
                }
            }
        }

        private void UpdatePreview(bool visible)
        {
            float now = Time.unscaledTime;
            bool hasFreshMessage = false;
            for (int i = 0; i < PreviewCapacity; i++)
            {
                float elapsed = now - previewArrivals[i];
                float alpha = visible && previewLines[i].text.Length > 0
                    ? Mathf.Clamp01((PreviewHold + PreviewFade - elapsed) / PreviewFade)
                    : 0f;
                previewRows[i].alpha = alpha;
                hasFreshMessage |= alpha > 0f;
            }
            if (preview.activeSelf != hasFreshMessage)
            {
                preview.SetActive(hasFreshMessage);
            }
        }

        private void Open()
        {
            if (!available() || panel.activeSelf || EventSystem.current == null)
            {
                return;
            }
            previousSelection = EventSystem.current.currentSelectedGameObject;
            unread = 0;
            launcherLabel.text = "房间聊天  [Enter]";
            status.text = "";
            launcher.SetActive(false);
            preview.SetActive(false);
            panel.SetActive(true);
            openedFrame = Time.frameCount;
            RefreshHistory(followNewest: true);
            draft.Select();
            draft.ActivateInputField();
        }

        private void Close()
        {
            if (!panel.activeSelf)
            {
                return;
            }
            closedFrame = Time.frameCount;
            panel.SetActive(false);
            if (EventSystem.current != null)
            {
                launcher.SetActive(available());
                EventSystem.current.SetSelectedGameObject(
                    previousSelection != null && previousSelection.activeInHierarchy ? previousSelection : null);
            }
            previousSelection = null;
        }

        private void OnDraftEnded(string value)
        {
            if (panel.activeSelf && !draft.wasCanceled && string.IsNullOrEmpty(Input.compositionString) &&
                EnterPressed())
            {
                Submit();
            }
        }

        private static bool EnterPressed() =>
            Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);

        private void Submit()
        {
            if (!panel.activeSelf || !string.IsNullOrEmpty(Input.compositionString))
            {
                return;
            }
            if (openedFrame == Time.frameCount)
            {
                draft.Select();
                draft.ActivateInputField();
                return;
            }
            if (string.IsNullOrWhiteSpace(draft.text))
            {
                draft.text = "";
                Close();
                return;
            }
            if (Time.unscaledTime < nextSendAt)
            {
                status.text = "消息发送太快，请稍等。";
            }
            else if (!send(draft.text))
            {
                status.text = "请输入有效消息。";
            }
            else
            {
                nextSendAt = Time.unscaledTime + 1f;
                draft.text = "";
                Close();
                return;
            }
            draft.Select();
            draft.ActivateInputField();
        }

        private void RefreshHistory(bool followNewest)
        {
            history.text = string.Join("\n", recent);
            history.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                Mathf.Max(scroll.viewport.rect.height, history.preferredHeight));
            if (followNewest)
            {
                scroll.verticalNormalizedPosition = 0;
            }
        }
    }
}
