using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>One craftable schematic (schematic.h <c>SchematicInfo</c>): two component slots with up to
    /// 3 alternative prototypes each, the parallel product list (the matched alternative index picks the
    /// product variant), and the produced quantity.</summary>
    public sealed class SchematicInfo
    {
        public int Id;              // its base key in rules/schematic.mes (…0)
        public string Name;         // resolved from mes/schematic_text.mes
        public string Description;
        public int ArtNum;          // interface art of the drawing
        public int[] Item1 = Array.Empty<int>(); // component 1 alternatives (prototype ids = file number + 20)
        public int[] Item2 = Array.Empty<int>();
        public int[] Product = Array.Empty<int>(); // parallel to the matched alternative
        public int Qty = 1;

        /// <summary>A discipline's title page (key 6000+10·tech) — what the book shows when the crafter
        /// knows no schematic of that discipline. The engine draws it like any page (its components are
        /// the placeholder "Component 1/2" prototypes) but never crafts from it (schematic_ui.c:1428).</summary>
        public bool IsTitlePage => Id >= SchematicTable.TitlePageBase && Id < SchematicTable.TitlePageBase + 80;

        // schematic_ui_process uses the second slot only when the first matched its default.
        public int? ProductFor(int first, int second)
        {
            int variant = first != 0 ? first : second;
            return variant >= 0 && variant < Product.Length ? Product[variant] : null;
        }
    }

    /// <summary>
    /// The crafting registry — ports schematic_ui.c's model: <c>rules/schematic.mes</c> holds 7 consecutive
    /// keys per schematic (name line, description line, art, item1 list, item2 list, product list, qty;
    /// schematic_ui.c:18-24), with name/description line numbers resolved through
    /// <c>mes/schematic_text.mes</c>. Learned (tech-degree) schematics live at
    /// <c>1990 + 200·tech + 10·degree</c> (tech.c <c>tech_schematic_get</c>); found ones at 4000+.
    /// </summary>
    public sealed class SchematicTable
    {
        /// <summary>The title page of discipline <c>t</c> is key <c>6000 + 10·t</c> (schematic_ui.c:991).</summary>
        public const int TitlePageBase = 6000;

        /// <summary>The file stores BASIC prototype numbers; the prototype object's id is that plus 20
        /// (schematic_ui.c reads every item through <c>sub_4685A0</c> → proto.c <c>sub_468860</c>).
        /// <see cref="SchematicInfo"/> holds prototype ids, the number space the rest of the game uses.</summary>
        public const int BasicPrototypeOffset = 20;

        private readonly Dictionary<int, SchematicInfo> _byId = new Dictionary<int, SchematicInfo>();

        public static SchematicTable Read(MesFile rules, MesFile text)
        {
            var table = new SchematicTable();
            if (rules == null) return table;

            foreach (KeyValuePair<int, string> e in rules.Entries)
            {
                int id = e.Key;
                if (id % 10 != 0) continue; // a schematic's base key; +1..+6 are its other fields

                var s = new SchematicInfo { Id = id };
                s.Name = text?.Get(Int(rules.Get(id), -1));
                s.Description = text?.Get(Int(rules.Get(id + 1), -1));
                s.ArtNum = Int(rules.Get(id + 2), -1);
                s.Item1 = Alternatives(rules.Get(id + 3));
                s.Item2 = Alternatives(rules.Get(id + 4));
                s.Product = Alternatives(CorrectedProducts(id, rules.Get(id + 5)));
                s.Qty = Math.Max(1, Int(rules.Get(id + 6), 1));
                table._byId[id] = s;
            }
            return table;
        }

        // Correction to the shipped rules/schematic.mes (see
        // documentation_unity/gameplay-options.md): the found schematic 5050 "Illuminated Decoy" — a Clockwork
        // Decoy and an Electric Light — names basic prototype 15176 as its product, the Medical Arachnid
        // of the record before it (5040). The Illuminated Decoy is basic prototype 15170 (its neighbour
        // 5060 "Explosive Decoy" rightly makes 15171). Only the shipped value is replaced: a file that
        // says anything else is taken at its word.
        private const int IlluminatedDecoySchematic = 5050;
        private const string IlluminatedDecoyShippedProduct = "15176", IlluminatedDecoyProduct = "15170";

        private static string CorrectedProducts(int id, string products)
            => id == IlluminatedDecoySchematic && products != null && products.Trim() == IlluminatedDecoyShippedProduct
                ? IlluminatedDecoyProduct : products;

        public SchematicInfo Get(int id) => _byId.TryGetValue(id, out SchematicInfo s) ? s : null;

        public IReadOnlyCollection<SchematicInfo> All => _byId.Values;

        /// <summary>The schematic a tech degree grants (tech.c:450): <c>1990 + 200·tech + 10·degree</c>.</summary>
        public static int TitlePage(int tech) => TitlePageBase + 10 * tech;

        public static int LearnedSchematic(int tech, int degree) => 1990 + 200 * tech + 10 * degree;

        /// <summary>The discipline of a learned-range schematic (schematic_ui.c:944).</summary>
        public static int TechFromLearned(int id) => (id - 2000) / 200;

        // "10061 10062" → up to 3 alternatives; remaining slots repeat the LAST value (schematic_ui.c:1052).
        private static int[] Alternatives(string value)
        {
            if (string.IsNullOrEmpty(value)) return Array.Empty<int>();
            // strtok(str, " ") and atoi preserve the position of a malformed alternative.
            string[] parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return Array.Empty<int>();
            var alts = new int[3];
            for (int i = 0; i < alts.Length; i++)
                alts[i] = i < parts.Length ? MesFile.Atoi(parts[i]) + BasicPrototypeOffset : alts[i - 1];
            return alts;
        }

        private static int Int(string v, int fallback)
            => v != null && int.TryParse(v.Trim(), out int n) ? n : fallback;
    }
}
