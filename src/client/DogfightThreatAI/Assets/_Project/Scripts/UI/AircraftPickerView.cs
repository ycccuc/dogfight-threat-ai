using System;
using DogfightThreatAI.UI.Menu;
using UnityEngine;
using UnityEngine.UI;

namespace DogfightThreatAI.UI
{
    public sealed class AircraftPickerView : MonoBehaviour
    {
        [SerializeField] private Button previousButton;
        [SerializeField] private Button nextButton;
        [SerializeField] private Image preview;
        [SerializeField] private Text aircraftName;
        [SerializeField] private GameObject lockedNote;
        private CanvasGroup previousArrow;
        private CanvasGroup nextArrow;

        internal Button PreviousButton => previousButton;
        internal Button NextButton => nextButton;

        private void Awake()
        {
            previousArrow = DrawArrow(previousButton, -1);
            nextArrow = DrawArrow(nextButton, 1);
        }

        public void Bind(Action<int> move)
        {
            previousButton.onClick.AddListener(() => move(-1));
            nextButton.onClick.AddListener(() => move(1));
        }

        public void Present(Sprite sprite, string displayName, bool locked, bool canCycle)
        {
            preview.sprite = sprite;
            aircraftName.text = displayName;
            lockedNote.SetActive(locked);
            bool selectable = canCycle && !locked;
            previousButton.interactable = nextButton.interactable = selectable;
            if (previousArrow != null && nextArrow != null)
            {
                previousArrow.alpha = nextArrow.alpha = selectable ? 1f : .45f;
            }
        }

        private static CanvasGroup DrawArrow(Button button, int direction)
        {
            var label = button.GetComponentInChildren<Text>();
            if (label != null)
            {
                label.gameObject.SetActive(false);
            }
            var arrow = MenuUi.Rect("Aircraft arrow", button.transform, 0, 0, 26, 28);
            arrow.anchorMin = arrow.anchorMax = arrow.pivot = new Vector2(.5f, .5f);
            arrow.anchoredPosition = Vector2.zero;
            var display = arrow.gameObject.AddComponent<CanvasGroup>();
            display.blocksRaycasts = false;
            for (int half = -1; half <= 1; half += 2)
            {
                var stroke = MenuUi.Image("Arrow stroke", arrow, MenuUi.Ivory, 0, 0, 15f, 3.5f).rectTransform;
                stroke.anchorMin = stroke.anchorMax = stroke.pivot = new Vector2(.5f, .5f);
                stroke.anchoredPosition = new Vector2(0f, half * 4.4f);
                stroke.localRotation = Quaternion.Euler(0f, 0f, -half * direction * 45f);
            }
            return display;
        }
    }
}
