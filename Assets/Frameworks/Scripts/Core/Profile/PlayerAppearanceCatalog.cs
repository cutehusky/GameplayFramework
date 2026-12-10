using System;
using System.Collections.Generic;
using UnityEngine;

namespace Frameworks.Scripts.Core.Profile
{
    // The art for each avatar and profile background id the backend accepts (see GET /players/appearances).
    // Unknown ids fall back to the first entry, so an older client still shows something.
    [CreateAssetMenu(menuName = "Gameplay Framework/Player Appearance Catalog")]
    public sealed class PlayerAppearanceCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            public string id;
            public string displayName;
            public Sprite sprite;
            // Accent used for selection rings and highlights.
            public Color accent = Color.white;
        }

        [SerializeField] private List<Entry> avatars = new();
        [SerializeField] private List<Entry> backgrounds = new();

        public IReadOnlyList<Entry> Avatars => avatars;
        public IReadOnlyList<Entry> Backgrounds => backgrounds;

        public Entry Avatar(string id) => Find(avatars, id);

        public Entry Background(string id) => Find(backgrounds, id);

        private static Entry Find(List<Entry> entries, string id)
        {
            foreach (var entry in entries)
                if (entry.id == id)
                    return entry;
            return entries.Count > 0 ? entries[0] : null;
        }
    }
}
