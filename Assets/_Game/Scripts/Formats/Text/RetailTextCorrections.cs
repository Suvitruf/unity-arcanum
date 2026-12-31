using System;
using System.Collections.Generic;

namespace Arcanum.Formats.Text
{
    /// <summary>
    /// Corrections to lines of the 1.0.7.4 message files that say something else than the data. A line is replaced
    /// only while it reads exactly as in the original, so a translation or a module with its own text keeps it.
    /// The rule for all such corrections is in documentation_unity/gameplay-options.md.
    /// </summary>
    public static class RetailTextCorrections
    {
        public readonly struct Line
        {
            public readonly string Path, Original, Corrected;
            public readonly int Key;

            internal Line(string path, int key, string original, string corrected)
            {
                Path = path;
                Key = key;
                Original = original;
                Corrected = corrected;
            }
        }

        private static readonly Line[] Lines =
        {
            // RB-58. The Great Helm (prototype 8219) has armour class 18, no resistance, and script 30291 takes one
            // point of Perception. The line is that of another helm.
            Effect(8199, "AC:3 DR:7 PE:-1", "AC:18 PE:-1"),

            // Regenerative Jackets (8168-8170) and the Creep Armour (8174): armour class 8, damage resistance 14.
            Effect(8148, "AC:10  DR:+5  FR:+5  NP:-20 Accelerated Healing, Requires Charges", "AC:8  DR:+14  FR:+5  NP:-20 Accelerated Healing, Requires Charges"),
            Effect(8149, "AC:10  DR:+5  FR:+5  NP:-20 Accelerated Healing", "AC:8  DR:+14  FR:+5  NP:-20 Accelerated Healing"),
            Effect(8150, "AC:10  DR:+5  FR:+5  NP:-20 Accelerated Healing", "AC:8  DR:+14  FR:+5  NP:-20 Accelerated Healing"),
            Effect(8154, "AC:10  DR:+5  FR:+5  NP:-10(+15) ++Backstab, Prowling", "AC:8  DR:+14  FR:+5  NP:-10(+15) ++Backstab, Prowling"),

            // Light-Fingered Gauntlets (8199), Gloves of Dexterity (8200) and Teamster Gloves (8225): damage resistance
            // and no armour class.
            Effect(8179, "AC:5  Bonus Pickpocket", "DR:+5  Bonus Pickpocket"),
            Effect(8180, "AC:3 DX:+2", "DR:+5 DX:+2"),
            Effect(8205, "AC:3, Carry: +1000, WP: -2", "DR:+3, Carry: +1000, WP: -2"),

            // Magick, Mystic and Arcane Chainmail (8243-8248): the magickal armour class grows with the resistances.
            Effect(8223, "AC:12(+5) ER:-10(+5) All Other Resistances(+10)", "AC:12(+10) ER:-10(+5) All Other Resistances(+10)"),
            Effect(8224, "AC:12(+5) ER:-10(+5) All Other Resistances(+10)", "AC:12(+10) ER:-10(+5) All Other Resistances(+10)"),
            Effect(8225, "AC:12(+5) ER:-10(+10) All Other Resistances(+15)", "AC:12(+15) ER:-10(+10) All Other Resistances(+15)"),
            Effect(8226, "AC:12(+5) ER:-10(+10) All Other Resistances(+15)", "AC:12(+15) ER:-10(+10) All Other Resistances(+15)"),
            Effect(8227, "AC:12(+5) ER:-10(+15) All Other Resistances(+20)", "AC:12(+20) ER:-10(+15) All Other Resistances(+20)"),
            Effect(8228, "AC:12(+5) ER:-10(+15) All Other Resistances(+20)", "AC:12(+20) ER:-10(+15) All Other Resistances(+20)"),

            // Charmed, Magick, Mystic and Arcane Robes (8252-8259): no magickal armour class, the engine writes a zero
            // into each of them (0 for OBJ_F_ARMOR_MAGIC_AC_ADJ in arcanum-ce proto.c:10073-10202).
            Effect(8232, "AC:3(+10) DR:3(+0) All Other Resistances(+10)", "AC:3(+0) DR:3(+0) All Other Resistances(+10)"),
            Effect(8233, "AC:3(+10) DR:3(+0) All Other Resistances(+10)", "AC:3(+0) DR:3(+0) All Other Resistances(+10)"),
            Effect(8234, "AC:3(+10) DR:3(+0) All Other Resistances(+20)", "AC:3(+0) DR:3(+0) All Other Resistances(+20)"),
            Effect(8235, "AC:3(+10) DR:3(+0) All Other Resistances(+20)", "AC:3(+0) DR:3(+0) All Other Resistances(+20)"),
            Effect(8236, "AC:3(+10) DR:3(+0) All Other Resistances(+35)", "AC:3(+0) DR:3(+0) All Other Resistances(+35)"),
            Effect(8237, "AC:3(+10) DR:3(+0) All Other Resistances(+35)", "AC:3(+0) DR:3(+0) All Other Resistances(+35)"),
            Effect(8238, "AC:3(+10) DR:3(+0) All Other Resistances(+50)", "AC:3(+0) DR:3(+0) All Other Resistances(+50)"),
            Effect(8239, "AC:3(+10) DR:3(+0) All Other Resistances(+50)", "AC:3(+0) DR:3(+0) All Other Resistances(+50)"),

            // The sounds of the wastes: the files are wasteland_day.wav and wasteland_night.wav.
            Scheme(4300, "wastland_day.wav /loop /time:5-19", "wasteland_day.wav /loop /time:5-19"),
            Scheme(4301, "wastland_night.wav /loop /time:19-0", "wasteland_night.wav /loop /time:19-0"),
            Scheme(4302, "wastland_night.wav /loop /time:0-5", "wasteland_night.wav /loop /time:0-5"),
        };

        public static IReadOnlyList<Line> All => Lines;

        private const string EffectFile = "mes/item_effect.mes";
        private const int PrototypeOffset = 20;

        /// <summary>A line of the numbers of an item: its key is the prototype less 20.</summary>
        private static Line Effect(int key, string original, string corrected)
            => new Line(EffectFile, key, original, corrected);

        private static Line Scheme(int key, string original, string corrected)
            => new Line("sound/schemelist.mes", key, original, corrected);

        /// <param name="isOfMod">Whether a mod brings this prototype. What is said of it is then the mod's own affair: it may
        /// have mended the thing to fit the words.</param>
        public static MesFile Apply(string path, MesFile file, Func<int, bool> isOfMod = null)
        {
            List<KeyValuePair<int, string>> changed = null;
            foreach (Line line in Lines)
            {
                if (!string.Equals(line.Path, path, StringComparison.OrdinalIgnoreCase) || file.Get(line.Key) != line.Original) continue;
                if (line.Path == EffectFile && isOfMod != null && isOfMod(line.Key + PrototypeOffset)) continue;
                changed ??= new List<KeyValuePair<int, string>>();
                changed.Add(new KeyValuePair<int, string>(line.Key, line.Corrected));
            }
            return changed == null ? file : file.MergedWith(new MesFile(changed));
        }
    }
}
