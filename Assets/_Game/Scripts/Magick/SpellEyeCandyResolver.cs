using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Magick
{
    /// <summary>
    /// Resolves a spell's eye-candy from the shipped data, porting the engine's animfx chain
    /// (magictech.c / animfx.c <c>animfx_build_eye_candy_effect</c> / tig art naming):
    /// <list type="number">
    /// <item><c>rules/SpellEyeCandy.mes</c>: key <c>spellNum*10 + fxType</c> → an entry like
    ///   <c>"Art: N, Palette: P, Scale: 75%, Blend: Add, Sound: S, Flags: overlay_f | animates, …"</c>
    ///   (block stride <c>step=10</c>, <c>num_fields=6</c>; see <see cref="SpellFxType"/>).</item>
    /// <item><c>art/eye_candy/eye_candy.mes</c>: art num N → base name →
    ///   <c>art/eye_candy/&lt;name&gt;_&lt;F|B|U&gt;.art</c> — the suffix follows the <c>Flags:</c> overlay layer
    ///   (<c>overlay_f</c>/<c>overlay_b</c>/<c>underlay</c>); <c>overlay_fb</c> spells ship BOTH a
    ///   <c>_F</c> and a <c>_B</c> file, drawn in front of and behind the target.</item>
    /// </list>
    /// <c>anim_forever</c> marks a looping overlay that stays attached until the spell ends — the visual of a
    /// maintained buff. Any missing step returns null → the caller uses the procedural fallback.
    /// </summary>
    public sealed class SpellEyeCandyResolver
    {
        private const int Step = 10;            // SpellEyeCandy.mes block stride
        private const int MaxSpells = 400;      // scan window for the name→num map (mes/spell.mes is 0-keyed)

        private readonly MesFile _spellEyeCandy, _eyeCandyNames;
        private readonly Dictionary<string, int> _spellNum = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <param name="spellNames"><c>mes/spell.mes</c> — key = spell number → name (for name-based lookups).</param>
        public SpellEyeCandyResolver(MesFile spellNames, MesFile spellEyeCandy, MesFile eyeCandyNames)
        {
            _spellEyeCandy = spellEyeCandy;
            _eyeCandyNames = eyeCandyNames;
            if (spellNames != null)
                for (int n = 0; n < MaxSpells; n++)
                {
                    string name = spellNames.Get(n);
                    if (!string.IsNullOrEmpty(name)) _spellNum[name.Trim()] = n;
                }
        }

        // magictech_fx_add/remove accept decimal keys, including suffixes 6..9. Those
        // carry into the next six-slot block. Native hit callbacks already supply a packed index.
        public static int Pack(int key) => key < 0 ? -1 : key / Step * SpellFxType.Count + key % Step;

        public static int ExternalKey(int packed) => packed < 0 || packed >= MaxSpells * SpellFxType.Count
            ? -1 : packed / SpellFxType.Count * Step + packed % SpellFxType.Count;

        public SpellFx ResolvePacked(int packed) => ExternalKey(packed) < 0 ? null
            : Resolve(packed / SpellFxType.Count, packed % SpellFxType.Count);

        public static int PlaybackSound(int sound, bool reverse, Func<int, bool> available)
        {
            if (!reverse || sound < 0) return sound;
            int alternate = sound - sound % Step + 8;
            return available(alternate) ? alternate : sound;
        }

        public int NameCount => _spellNum.Count;

        public int SpellNum(string name) =>
            name != null && _spellNum.TryGetValue(name.Trim(), out int n) ? n : -1;

        /// <summary>Fill a spell's <see cref="Spell.Fx"/> slots from the data (null slots for empty entries).</summary>
        public void ResolveInto(Spell spell)
        {
            if (spell == null) return;
            for (int t = 0; t < SpellFxType.Count; t++)
                spell.Fx[t] = Resolve(spell.Id, t);
        }

        /// <summary>The parsed eye-candy for one fx slot of a spell, or null when the data defines none.</summary>
        public SpellFx Resolve(int spellNum, int fxType)
        {
            if (spellNum < 0 || fxType < 0 || fxType >= SpellFxType.Count) return null;
            int key = spellNum * Step + fxType;
            SpellFx fx = ResolveKey(key);
            string entry = _spellEyeCandy?.Get(key);
            // animfx.c inherits slot sounds from the casting row only for authored Art rows.
            // AudioService validates the resulting ID against the installed sound catalogue.
            if (fx != null && fxType > 0 && entry != null && entry.IndexOf("Art:", StringComparison.OrdinalIgnoreCase) >= 0
                && entry.IndexOf("Sound:", StringComparison.OrdinalIgnoreCase) < 0)
            {
                int sound = ParseNamed(_spellEyeCandy.Get(spellNum * Step) ?? "", "Sound:", -1);
                if (sound >= 0) fx.Sound = sound + SoundOffsets[fxType];
            }
            if (fx?.ArtPath != null && fxType == SpellFxType.Projectile)
            {
                fx.FlightArtPaths = new string[4];
                for (int part = 0; part < 4; part++) fx.FlightArtPaths[part] = ArtPath(fx.ArtNumber + part, SuffixOf(fx.Layer));
            }
            return fx;
        }

        private static readonly int[] SoundOffsets = { 0, 4, 5, 6, 3, 7 };

        /// <summary>The parsed eye-candy at a RAW mes key — for tables that aren't spell-slotted (the same
        /// row format is shared by <c>Rules/ScriptEyeCandy.mes</c>, keyed 1:1 by the script fx number).</summary>
        public SpellFx ResolveKey(int mesKey)
        {
            if (_spellEyeCandy == null || mesKey < 0) return null;
            string entry = _spellEyeCandy.Get(mesKey);
            if (string.IsNullOrEmpty(entry)) return null;

            int artNum = ParseNamed(entry, "Art:", -1);
            var fx = new SpellFx
            {
                ArtNumber = artNum,
                Palette = ParseNamed(entry, "Palette:", 0),
                Sound = ParseNamed(entry, "Sound:", -1),
                ProjectileSpeed = ParseNamed(entry, "Proj Speed:", 0),
                LightColor = ParseLightColor(entry),
                LightArtNumber = ParseNamed(entry, "Light:", -1),
                ScalePercent = ParseScale(entry),
            };
            if (fx.LightArtNumber >= 0 && entry.IndexOf("Light Color:", StringComparison.OrdinalIgnoreCase) < 0)
                fx.LightColor = 0xFFFFFF; // animfx.c defaults an authored light to white

            // Flags: overlay_f | overlay_b | overlay_fb | underlay | animates | anim_forever | tinting | can_autoscale
            string flags = NamedToken(entry, "Flags:") ?? "overlay_f";
            bool hasF = HasFlag(flags, "overlay_f") || HasFlag(flags, "overlay_fb");
            bool hasB = HasFlag(flags, "overlay_b") || HasFlag(flags, "overlay_fb");
            bool underlay = HasFlag(flags, "underlay");
            fx.Loops = HasFlag(flags, "anim_forever");
            fx.Animates = fx.Loops || HasFlag(flags, "animates");
            fx.Layer = underlay ? SpellFxLayer.Underlay
                : hasF && hasB ? SpellFxLayer.ForegroundAndBackground
                : hasB ? SpellFxLayer.Background
                : SpellFxLayer.Foreground;

            // "Blend: none" (or absent) is opaque; anything else composites translucently (animfx.c:
            // blend != 0 sets ANIMFX_LIST_ENTRY_TRANSLUCENCY).
            string blend = NamedToken(entry, "Blend:");
            fx.Translucent = blend != null && !string.Equals(blend, "none", StringComparison.OrdinalIgnoreCase);

            fx.ArtPath = ArtPath(artNum, SuffixOf(fx.Layer));
            if (fx.ArtPath == null) return fx.Sound >= 0 || fx.LightArtNumber >= 0 ? fx : null; // sound/light-only entries are valid
            if (hasF && hasB) fx.BackArtPath = ArtPath(artNum, "B");
            return fx;
        }

        /// <summary>The <c>Proj Speed:</c> of an entry, 0 without one. <c>rules/WeaponEyeCandy.mes</c> has entries with
        /// nothing else in them.</summary>
        public int ProjectileSpeed(int mesKey) => ParseNamed(_spellEyeCandy?.Get(mesKey) ?? "", "Proj Speed:", 0);

        private static string SuffixOf(SpellFxLayer layer)
            => layer == SpellFxLayer.Underlay ? "U" : layer == SpellFxLayer.Background ? "B" : "F";

        private string ArtPath(int number, string suffix)
        {
            string name = number > 0 ? _eyeCandyNames?.Get(number)?.Trim() : null;
            return string.IsNullOrEmpty(name) ? null : $"art/eye_candy/{name}_{suffix}.art";
        }

        private static int ParseScale(string entry)
        {
            int scale = ParseNamed(entry, "Scale:", 100);
            switch (scale)
            {
                case 50: case 62: case 75: case 87: case 100: case 125: case 150: case 200: return scale;
                default: return 50; // engine's fallback is the first supported scale
            }
        }

        /// <summary>The eye-candy <c>.art</c> path for a spell name's fx type (legacy name-based path), or null.</summary>
        public string ResolvePath(string spellName, int fxType) => Resolve(SpellNum(spellName), fxType)?.ArtPath;

        /// <summary>The <c>Palette:</c> value for a spell name's fx (the recolour the art renders with), or 0.</summary>
        public int ResolvePalette(string spellName, int fxType) => Resolve(SpellNum(spellName), fxType)?.Palette ?? 0;

        // Whether a "|"-separated flag list contains a token exactly (so overlay_f ≠ overlay_fb).
        private static bool HasFlag(string flagList, string flag)
        {
            foreach (string raw in flagList.Split('|'))
                if (string.Equals(raw.Trim(), flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // "Light Color: (r @ g @ b)" → packed 0xRRGGBB (0 when absent).
        private static int ParseLightColor(string entry)
        {
            int i = entry.IndexOf("Light Color:", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return 0;
            int p = i + "Light Color:".Length;
            int r = ReadIntSkipping(entry, ref p);
            int g = ReadIntSkipping(entry, ref p);
            int b = ReadIntSkipping(entry, ref p);
            return (r << 16) | (g << 8) | b;
        }

        private static int ReadIntSkipping(string s, ref int p)
        {
            while (p < s.Length && !char.IsDigit(s[p])) p++;
            int start = p;
            while (p < s.Length && char.IsDigit(s[p])) p++;
            return p > start && int.TryParse(s.Substring(start, p - start), out int v) ? v : 0;
        }

        // Parse the int after a named key in an entry like "Art: 5, Palette: 2, …" (word-boundary aware).
        private static int ParseNamed(string entry, string key, int fallback)
        {
            int i = -1;
            while ((i = entry.IndexOf(key, i + 1, StringComparison.OrdinalIgnoreCase)) >= 0)
                if (i == 0 || !char.IsLetterOrDigit(entry[i - 1])) break;
            if (i < 0) return fallback;
            i += key.Length;
            while (i < entry.Length && (entry[i] == ' ' || entry[i] == '\t')) i++;
            int start = i;
            if (i < entry.Length && entry[i] == '-') i++;
            while (i < entry.Length && char.IsDigit(entry[i])) i++;
            return i > start && int.TryParse(entry.Substring(start, i - start), out int v) ? v : fallback;
        }

        // The comma-delimited token following a "Key:" label, trimmed (null if absent).
        private static string NamedToken(string entry, string key)
        {
            int i = entry.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            int p = i + key.Length;
            while (p < entry.Length && (entry[p] == ' ' || entry[p] == '\t')) p++;
            int c = entry.IndexOf(',', p);
            return (c >= 0 ? entry.Substring(p, c - p) : entry.Substring(p)).Trim();
        }
    }
}
