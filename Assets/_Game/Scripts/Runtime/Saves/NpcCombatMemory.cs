using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Newtonsoft.Json;

namespace Arcanum.Runtime.Saves
{
    /// <summary>The NPC's combat focus, last attacker and ordered OBJ_F_NPC_SHIT_LIST_IDX survive sector unload.</summary>
    public sealed class NpcCombatMemory
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string Focus, LastAttacker;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<string> Enemies;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public long WipeAtMs;

        public NpcCombatMemory Clone()
        {
            var copy = (NpcCombatMemory)MemberwiseClone();
            if (Enemies != null) copy.Enemies = new List<string>(Enemies);
            return copy;
        }

        public static NpcCombatMemory From(byte[] focus, byte[] attacker, List<string> enemies)
        {
            string target = Handle(focus), last = Handle(attacker);
            if (target == null && last == null && (enemies == null || enemies.Count == 0)) return null;
            return new NpcCombatMemory
            {
                Focus = target,
                LastAttacker = last,
                Enemies = enemies == null ? null : new List<string>(enemies)
            };
        }

        private static string Handle(byte[] oid)
            => oid != null && oid.Length >= 2 && (oid[0] != 0 || oid[1] != 0) ? ObjectInstance.OidKey(oid) : null;

        internal static bool Same(NpcCombatMemory a, NpcCombatMemory b)
        {
            if (a?.Focus != b?.Focus || a?.LastAttacker != b?.LastAttacker || (a?.WipeAtMs ?? 0) != (b?.WipeAtMs ?? 0)) return false;
            int count = a?.Enemies?.Count ?? 0;
            if (count != (b?.Enemies?.Count ?? 0)) return false;
            for (int i = 0; i < count; i++) if (a.Enemies[i] != b.Enemies[i]) return false;
            return true;
        }

        internal void Remember(string oid)
        {
            if (oid == null) return;
            Enemies ??= new List<string>();
            if (!Enemies.Contains(oid)) Enemies.Add(oid);
        }

        internal void RemoveAt(int index)
        {
            int last = Enemies.Count - 1;
            Enemies[index] = Enemies[last];
            Enemies.RemoveAt(last);
        }
    }
}
