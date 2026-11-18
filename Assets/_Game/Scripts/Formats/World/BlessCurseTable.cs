using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>One blessing or curse from <c>mes/gamebless.mes</c> / <c>mes/gamecurse.mes</c>.</summary>
    public sealed class BlessCurseEntry
    {
        public int Id;                 // engine blessing/curse id (mes key / 10); shipped ids are 50–67
        public string LogEntry;        // key id*10+0 — the logbook line (mandatory)
        public int EffectNum;          // key id*10+1 — effect.mes number (0 when unparseable, e.g. the "XXX" placeholders)
        public string ActivateMessage; // key id*10+2 — floated when received (optional)
    }

    /// <summary>
    /// Reads <c>mes/gamebless.mes</c> / <c>mes/gamecurse.mes</c> (ports bless.c/curse.c
    /// <c>bless_copy_field</c> 0x4C4170): each blessing is a bank of 10 keys at id·10 —
    /// {+0 log entry, +1 effect number, +2 activation message}. Ids below 50 are reserved and ignored
    /// (the engine bails on <c>bless &lt; 50</c>). Key 1000 is the generic receipt message
    /// ("You have received a Blessing!" / "…a curse!").
    /// </summary>
    public sealed class BlessCurseTable
    {
        private readonly Dictionary<int, BlessCurseEntry> _byId = new Dictionary<int, BlessCurseEntry>();

        /// <summary>The generic receipt message (key 1000), floated when an entry has no message of its own.</summary>
        public string GenericMessage { get; private set; }

        public BlessCurseEntry Get(int id) => _byId.TryGetValue(id, out BlessCurseEntry e) ? e : null;

        public IEnumerable<BlessCurseEntry> Entries => _byId.Values;

        public static BlessCurseTable Read(MesFile mes)
        {
            var table = new BlessCurseTable();
            if (mes == null) return table;

            foreach (KeyValuePair<int, string> kv in mes.Entries)
            {
                if (kv.Key == 1000) { table.GenericMessage = kv.Value; continue; }
                int id = kv.Key / 10;
                if (id < 50) continue; // reserved band, never served by the engine
                if (!table._byId.TryGetValue(id, out BlessCurseEntry entry))
                    table._byId[id] = entry = new BlessCurseEntry { Id = id };
                switch (kv.Key % 10)
                {
                    case 0: entry.LogEntry = kv.Value; break;
                    case 1: entry.EffectNum = int.TryParse(kv.Value, out int num) ? num : 0; break; // "XXX" stubs → 0
                    case 2: entry.ActivateMessage = kv.Value; break;
                }
            }
            return table;
        }
    }
}
