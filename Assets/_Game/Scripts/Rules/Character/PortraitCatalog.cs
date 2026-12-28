using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Runtime.Character
{
    /// <summary>Stock portraits first, then optional user portraits numbered 1 through 999.</summary>
    internal sealed class PortraitCatalog
    {
        private readonly Dictionary<int, string> _names = new Dictionary<int, string>();
        private readonly List<int> _ids = new List<int>();

        public PortraitCatalog(MesFile stock, MesFile custom)
        {
            Add(stock, false);
            Add(custom, true);
        }

        private void Add(MesFile entries, bool custom)
        {
            if (entries == null) return;
            int first = _ids.Count;
            foreach (KeyValuePair<int, string> entry in entries.Entries)
            {
                if (entry.Key < 1 || (entry.Key < 1000) != custom || string.IsNullOrWhiteSpace(entry.Value)) continue;
                if (!_names.ContainsKey(entry.Key)) _ids.Add(entry.Key);
                _names[entry.Key] = entry.Value.Trim().ToLowerInvariant();
            }
            _ids.Sort(first, _ids.Count - first, Comparer<int>.Default);
        }

        public string Name(int id) => _names.TryGetValue(id, out string name) ? name : null;

        public void Select(Race race, bool female, List<int> result)
        {
            result.Clear();
            string code = CharacterIdentity.Code(race, female);
            if (code == null) return;
            foreach (int id in _ids)
            {
                string name = _names[id];
                if (name.StartsWith(code, StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("any", StringComparison.Ordinal)) result.Add(id);
            }
        }
    }
}
