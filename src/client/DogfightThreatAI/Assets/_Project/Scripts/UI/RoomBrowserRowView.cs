using System;
using UnityEngine;
using UnityEngine.UI;

namespace DogfightThreatAI.UI
{
    public sealed class RoomBrowserRowView : MonoBehaviour
    {
        [SerializeField] private Button button;
        [SerializeField] private GameObject selection;
        [SerializeField] private Text roomName;
        [SerializeField] private Text roomId;
        [SerializeField] private Text playerCount;
        [SerializeField] private Text stage;

        public void Bind(string id, string displayName, string count, string status, Action select)
        {
            roomId.text = id;
            roomName.supportRichText = false;
            roomName.text = displayName;
            playerCount.text = count;
            stage.text = status;
            button.onClick.AddListener(() => select());
        }

        public void SetSelected(bool selected)
        {
            selection.SetActive(selected);
        }
    }
}
