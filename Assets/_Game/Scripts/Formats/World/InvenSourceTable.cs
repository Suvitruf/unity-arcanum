using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>One inventory-source set from <c>rules/InvenSource.mes</c>.</summary>
    public sealed class InvenSourceSet
    {
        public int Id;
        public string Name;
        public int MinCoins;
        public int MaxCoins;
        /// <summary>(chance 1–100, basic prototype number) — each entry rolls independently.</summary>
        public readonly List<(int Rate, int Proto)> Items = new List<(int, int)>();
    }

    /// <summary>
    /// Reads <c>rules/InvenSource.mes</c> (ports invensource.c <c>parse_invensource_entry</c>): each entry is
    /// <c>{id}{Name: minCoins,maxCoins rate,proto rate,proto …}</c> — the first pair after the colon is the
    /// gold range, every following pair is an item that spawns when <c>d100 ≤ rate</c>
    /// (item.c <c>item_generate_inventory</c>). Merchants and containers reference a set by id
    /// (<c>OBJ_F_CRITTER_INVENTORY_SOURCE</c> 239 / <c>OBJ_F_CONTAINER_INVENTORY_SOURCE</c> 61).
    /// </summary>
    public sealed class InvenSourceTable
    {
        private readonly Dictionary<int, InvenSourceSet> _byId = new Dictionary<int, InvenSourceSet>();

        public InvenSourceSet Get(int id) => _byId.TryGetValue(id, out InvenSourceSet s) ? s : null;

        public int Count => _byId.Count;

        public static InvenSourceTable Read(MesFile mes)
        {
            var table = new InvenSourceTable();
            if (mes == null) return table;
            foreach (KeyValuePair<int, string> e in mes.Entries)
            {
                if (e.Key <= 0 || string.IsNullOrEmpty(e.Value)) continue; // list 0 is reserved
                int colon = e.Value.IndexOf(':');
                if (colon < 0) continue;
                var set = new InvenSourceSet { Id = e.Key, Name = e.Value.Substring(0, colon).Trim() };

                string[] pairs = e.Value.Substring(colon + 1)
                    .Split(new[] { ' ', '\t', '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
                bool first = true;
                foreach (string pair in pairs)
                {
                    int comma = pair.IndexOf(',');
                    if (comma <= 0) continue;
                    if (!int.TryParse(pair.Substring(0, comma).Trim(), out int a)) continue;
                    if (!int.TryParse(pair.Substring(comma + 1).Trim(), out int b)) continue;
                    if (first) { set.MinCoins = a; set.MaxCoins = b; first = false; }
                    else set.Items.Add((a, b));
                }
                table._byId[e.Key] = set;
            }
            return table;
        }
    }
}
