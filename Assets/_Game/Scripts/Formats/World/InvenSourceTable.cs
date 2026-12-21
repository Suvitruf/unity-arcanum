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
        /// <summary><c>rules/InvenSourceBuy.mes</c>: the keeper of this set buys anything.</summary>
        public bool BuysAll;
        /// <summary><c>rules/InvenSourceBuy.mes</c>: the basic prototype numbers the keeper of this set
        /// buys. Empty with <see cref="BuysAll"/> false: it buys nothing.</summary>
        public readonly HashSet<int> Buys = new HashSet<int>();

        /// <summary><c>item_check_invensource_buy_list</c>'s test of one set (item.c:2229-2238).</summary>
        public bool BuysPrototype(int basicPrototype) => BuysAll || Buys.Contains(basicPrototype);
    }

    /// <summary>
    /// Reads <c>rules/InvenSource.mes</c> (ports invensource.c <c>parse_invensource_entry</c>, retail
    /// 0x4BF7B0): each entry is <c>{id}{Name: minCoins,maxCoins rate,proto rate,proto …}</c> — the first
    /// pair after the colon is the gold range, every following pair is an item that spawns when
    /// <c>d100 ≤ rate</c> (item.c <c>sub_463E20</c>). Merchants and containers reference a set by id
    /// (<c>OBJ_F_CRITTER_INVENTORY_SOURCE</c> 239 / <c>OBJ_F_CONTAINER_INVENTORY_SOURCE</c> 61).
    /// <para>The engine reads the pairs with <c>strtok</c>, alternating the delimiter — up to the next
    /// comma, then up to the next space — and <c>atoi</c>, which skips leading blanks and stops at the
    /// first character that is not a digit. The shipped file leans on that: <c>40,6075, 40,15183</c>
    /// and <c>80, 6167</c> are good pairs, and in <c>100,10140 10141 100,7038</c> the pair after 10140
    /// is (10141, 7038).</para>
    /// </summary>
    public sealed class InvenSourceTable
    {
        private const int MaxPairs = 300; // InvenSourceSet's arrays

        private readonly Dictionary<int, InvenSourceSet> _byId = new Dictionary<int, InvenSourceSet>();

        public InvenSourceSet Get(int id) => _byId.TryGetValue(id, out InvenSourceSet s) ? s : null;

        public int Count => _byId.Count;

        public static InvenSourceTable Read(MesFile mes)
        {
            var table = new InvenSourceTable();
            if (mes == null) return table;
            // Entries are numbered from 1 without a gap; the first missing number ends the table
            // (invensource.c:201-212).
            for (int id = 1; mes.TryGet(id, out string line); id++)
                table._byId[id] = Parse(id, line);
            return table;
        }

        /// <summary>Adds <c>rules/InvenSourceBuy.mes</c> to the sets already read (invensource.c
        /// <c>parse_invensourcebuy_entry</c>, retail 0x4BFAA0). An entry is the word <c>ALL</c> (any
        /// case) or basic prototype numbers separated by blanks; an empty entry, or none for the set,
        /// buys nothing. The shipped file writes the set's name between the two braced fields —
        /// <c>{6}Junk Dealer:{all}</c> — where the message-file reader skips it.</summary>
        public void ReadBuyLists(MesFile mes)
        {
            if (mes == null) return;
            foreach (InvenSourceSet set in _byId.Values)
            {
                set.BuysAll = false;
                set.Buys.Clear();
                if (!mes.TryGet(set.Id, out string line) || line == null) continue;
                string[] tokens = line.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length == 0) continue;
                if (string.Equals(tokens[0], "ALL", System.StringComparison.OrdinalIgnoreCase))
                {
                    set.BuysAll = true;
                    continue;
                }

                // More than the set's arrays hold is an error that leaves the list empty (invensource.c:243).
                if (tokens.Length > MaxPairs) continue;
                foreach (string token in tokens) set.Buys.Add(Atoi(token));
            }
        }

        /// <summary>One line of the file. A line that cannot be read to its end gives a set with a name
        /// and nothing in it, as the engine empties the whole set on an incomplete pair.</summary>
        public static InvenSourceSet Parse(int id, string line)
        {
            line ??= "";
            int colon = line.IndexOf(':');
            var set = new InvenSourceSet { Id = id, Name = (colon < 0 ? line : line.Substring(0, colon)).Trim() };
            if (colon < 0) return set;

            int at = colon + 1, pairs = 0;
            while (NextToken(line, ref at, ',', out string first))
            {
                if (!NextToken(line, ref at, ' ', out string second) || pairs > MaxPairs)
                {
                    set.MinCoins = set.MaxCoins = 0;
                    set.Items.Clear();
                    return set;
                }

                int a = Atoi(first), b = Atoi(second);
                if (pairs++ == 0)
                {
                    set.MinCoins = a;
                    set.MaxCoins = b;
                }
                else
                {
                    set.Items.Add((a, b));
                }
            }

            return set;
        }

        // strtok(NULL, delimiter): skips the delimiters in front, then takes everything up to the next one.
        private static bool NextToken(string text, ref int at, char delimiter, out string token)
        {
            while (at < text.Length && text[at] == delimiter) at++;
            if (at >= text.Length)
            {
                token = null;
                return false;
            }

            int start = at;
            while (at < text.Length && text[at] != delimiter) at++;
            token = text.Substring(start, at - start);
            if (at < text.Length) at++; // strtok writes a terminator over the delimiter and steps past it
            return true;
        }

        // atoi: leading white space, an optional sign, then digits up to the first other character.
        private static int Atoi(string text)
        {
            int i = 0, sign = 1, value = 0;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i < text.Length && (text[i] == '-' || text[i] == '+'))
            {
                if (text[i] == '-') sign = -1;
                i++;
            }

            for (; i < text.Length && text[i] >= '0' && text[i] <= '9'; i++) value = unchecked(value * 10 + (text[i] - '0'));
            return sign * value;
        }
    }
}
