using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// Parses the character <b>backgrounds</b> from the shipped data (engine <c>background.c</c>). A background is
    /// a <c>BACKGROUND_BLOCK_SIZE = 10</c>-key block in <c>rules/backgrnd.mes</c>: <c>+0</c> = description id,
    /// <c>+1</c> = effect number (into <c>effect.mes</c>), <c>+2</c> = race/gender conditions, <c>+3</c> = starting
    /// gold and <c>+4</c> = basic item prototypes in order, including duplicates. The name/body text lives in <c>mes/gameback.mes[descId]</c> as <c>"name\nbody"</c>. A background is
    /// legal for a PC when its conditions contain that PC's <c>&lt;race&gt;&lt;gender&gt;</c> code (e.g. "HGM") or
    /// "ANY". The effect reuses the same <c>effect.mes</c> parser as races/spells.
    /// </summary>
    public sealed class BackgroundLibrary
    {
        private const int BlockSize = 10;
        private const int FDescription = 0, FEffect = 1, FConditions = 2, FMoney = 3, FItems = 4;
        private const int MaxBlocks = 200;
        public sealed class Background
        {
            public int Index;
            public int DescriptionId;
            public string Name;
            public string Body;
            public int EffectNum = -1; // effect.mes number (−1 ⇒ no effect)
            public int Gold;
            public readonly List<int> Items = new List<int>();
            public string Conditions;  // race/gender legality string

            public bool IsLegalFor(Race race, bool female)
            {
                if (string.IsNullOrWhiteSpace(Conditions)) return true;
                string code = CharacterIdentity.Code(race, female);
                if (code == null) return false;
                string up = Conditions.ToUpperInvariant();
                return up.Contains("ANY") || up.Contains(code);
            }
        }

        private readonly List<Background> _all = new List<Background>();
        public IReadOnlyList<Background> All => _all;

        public BackgroundLibrary(MesFile backgrounds, MesFile descriptions)
        {
            if (backgrounds == null) return;
            for (int b = 0; b < MaxBlocks; b++)
            {
                string cond = backgrounds.Get(BlockSize * b + FConditions);
                string descRef = backgrounds.Get(BlockSize * b + FDescription);
                if (string.IsNullOrEmpty(cond) && string.IsNullOrEmpty(descRef)) continue; // not a background block

                int descId = ParseInt(descRef);
                string text = descId > 0 ? descriptions?.Get(descId) : null;
                text = text ?? descriptions?.Get(b); // fallback: keyed by block index

                var background = new Background
                {
                    Index = b,
                    DescriptionId = descId,
                    Name = NameOf(text) ?? $"Background {b}",
                    Body = BodyOf(text),
                    EffectNum = ParseInt(backgrounds.Get(BlockSize * b + FEffect), -1),
                    Gold = ParseInt(backgrounds.Get(BlockSize * b + FMoney)),
                    Conditions = cond,
                };
                string items = backgrounds.Get(BlockSize * b + FItems);
                if (!string.IsNullOrWhiteSpace(items))
                {
                    foreach (string token in items.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries))
                        if (int.TryParse(token, out int prototype) && prototype > 0) background.Items.Add(prototype);
                }
                _all.Add(background);
            }
        }

        public Background Find(int index) => _all.Find(bg => bg.Index == index);

        /// <summary>Backgrounds legal for a race + gender (what the chargen picker offers).</summary>
        public IEnumerable<Background> LegalFor(Race race, bool female)
        {
            foreach (Background bg in _all)
                if (bg.IsLegalFor(race, female)) yield return bg;
        }

        private static string NameOf(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            int nl = text.IndexOf('\n');
            return (nl >= 0 ? text.Substring(0, nl) : text).Trim();
        }

        private static string BodyOf(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            int nl = text.IndexOf('\n');
            return nl >= 0 ? text.Substring(nl + 1).Trim() : null;
        }

        private static int ParseInt(string s, int fallback = 0)
            => !string.IsNullOrEmpty(s) && int.TryParse(s.Trim(), out int v) ? v : fallback;
    }
}
