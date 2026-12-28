using System;
using System.Collections.Generic;
using System.Text;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// The merchant's barter chatter (dialog.c <c>dialog_copy_npc_generic_msg</c> 0x418780): what the NPC
    /// says when it offers a price, refuses an item, or can't pay full price. Each situation owns a key
    /// range in the generated tables <c>mes/gd_npc_{m,f}2{m,f}.mes</c> (chosen by NPC gender × PC gender);
    /// a random line is picked from the range. An NPC with a <c>SAP_DIALOG_OVERRIDE</c> dialog can override
    /// any range with its own line at key <c>range/100 + 11999</c> (<c>dialog_copy_npc_override_msg</c>
    /// 0x418870) — e.g. sell 800 → 12007. Lines are printf templates: <c>%d</c> is the price (and for
    /// "buy for less", a second <c>%d</c> is the NPC's remaining gold) — fill with <see cref="FormatPrices"/>.
    /// </summary>
    public sealed class NpcBarterLines
    {
        private readonly MesFile _mes;          // the gd_npc table for this NPC-gender × PC-gender pair
        private readonly DialogScript _override; // the NPC's SAP_DIALOG_OVERRIDE dlg (null = none)
        private readonly bool _pcIsMale;         // picks the override line's gender text variant
        private readonly Random _rng;
        private readonly string _listener;
        private readonly string _speaker;

        public NpcBarterLines(MesFile mes, DialogScript overrideDlg = null, bool pcIsMale = true, Random rng = null,
            string listener = null, string speaker = null)
        {
            _mes = mes;
            _override = overrideDlg;
            _pcIsMale = pcIsMale;
            _rng = rng ?? new Random();
            _listener = listener;
            _speaker = speaker;
        }

        // The engine ranges (inven_ui.c:3808–3865 callers → dialog.c wrappers 0x413490..0x413880).
        public string SellMsg() => Line(800, 899);              // NPC agrees to sell (PC buying); %d = price
        public string WontSellMsg() => Line(900, 999);          // NPC won't sell this item
        public string NormallyWontSellMsg() => Line(1000, 1099); // Master-haggle override preface
        public string BuyMsg() => Line(1100, 1199);             // NPC agrees to buy (PC selling); %d = price
        public string WontBuyMsg() => Line(1200, 1299);         // NPC won't buy this item
        public string NormallyWontBuyMsg() => Line(1300, 1399); // Expert-haggle override preface
        public string BuyForLessMsg() => Line(1400, 1499);      // %d = price, %d = the NPC's remaining gold
        public string WontBuyStolenMsg() => Line(4600, 4699);   // stolen goods, and the NPC is no fence

        /// <summary>A line from an arbitrary generic range (engine <c>dialog_copy_npc_generic_msg</c>) —
        /// service-order acknowledgements (2100–2199), expert-training refusals (6200–6399), etc.</summary>
        public string GenericLine(int lo, int hi) => Line(lo, hi);

        // A range's line: the per-NPC override dlg line first (range/100 + 11999), else a random entry
        // from the gd_npc table's range. Null when neither source has one (caller falls back).
        private string Line(int lo, int hi)
        {
            if (_override != null && _override.TryGet(lo / 100 + 11999, out DialogLine line))
                return (_pcIsMale ? line.Text : line.Text2) ?? "";

            if (_mes == null) return null;
            var present = new List<int>();
            for (int k = lo; k <= hi; k++)
                if (!string.IsNullOrEmpty(_mes.Get(k)))
                    present.Add(k);
            if (present.Count == 0) return null;
            return DialogText.Expand(_mes.Get(present[_rng.Next(present.Count)]).Trim(), _listener, _speaker);
        }

        /// <summary>Fills a template's printf placeholders with prices, in order (the engine snprintf-formats
        /// the picked line with the cost — and the NPC's gold for "buy for less"). Handles <c>%d</c> and the
        /// odd <c>%i</c>; a literal <c>%%</c> stays a single <c>%</c>.</summary>
        public static string FormatPrices(string template, params int[] values)
        {
            if (string.IsNullOrEmpty(template) || values == null || values.Length == 0) return template;
            var sb = new StringBuilder(template.Length + 16);
            int next = 0;
            for (int i = 0; i < template.Length; i++)
            {
                char c = template[i];
                if (c == '%' && i + 1 < template.Length)
                {
                    char spec = template[i + 1];
                    if (spec == 'd' || spec == 'i') { sb.Append(next < values.Length ? values[next++] : 0); i++; continue; }
                    if (spec == '%') { sb.Append('%'); i++; continue; }
                }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
