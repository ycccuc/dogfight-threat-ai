using System;
using System.Collections.Generic;
using UnityEngine;

namespace DogfightThreatAI.Gameplay.Config
{
    [CreateAssetMenu(menuName = "DogfightThreatAI/Aircraft Appearances")]
    public sealed class AircraftAppearanceCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            [SerializeField] private byte id;
            [SerializeField] private string displayName;
            [SerializeField] private Sprite sprite;

            public byte Id => id;
            public string DisplayName => displayName;
            public Sprite Sprite => sprite;
        }

        [SerializeField] private Entry[] entries = Array.Empty<Entry>();
        public IReadOnlyList<Entry> Entries => entries;
        public Entry First => Array.Find(entries, IsAvailable);

        public Entry Find(byte id)
        {
            foreach (Entry entry in entries)
            {
                if (IsAvailable(entry) && entry.Id == id)
                {
                    return entry;
                }
            }
            return null;
        }

        public Entry Cycle(byte currentId, int direction)
        {
            int index = Array.FindIndex(entries, entry => entry?.Id == currentId);
            if (index < 0)
            {
                return First;
            }

            int step = Math.Sign(direction);
            for (int i = 0; i < entries.Length; i++)
            {
                index = (index + step + entries.Length) % entries.Length;
                if (IsAvailable(entries[index]))
                {
                    return entries[index];
                }
            }
            return null;
        }

        private static bool IsAvailable(Entry entry) => entry != null && entry.Sprite != null;
    }
}
