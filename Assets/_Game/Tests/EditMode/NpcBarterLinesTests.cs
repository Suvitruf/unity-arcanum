using System.Collections.Generic;
using NUnit.Framework;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the barter-chatter source (dialog.c <c>dialog_copy_npc_generic_msg</c>): range picks
    /// from the gd_npc tables, the per-NPC override at dlg line <c>range/100 + 11999</c>, and the printf
    /// <c>%d</c> price formatting the engine applies to the picked line.</summary>
    public class NpcBarterLinesTests
    {
        private static MesFile Mes(params (int key, string text)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach ((int key, string text) in entries) list.Add(new KeyValuePair<int, string>(key, text));
            return new MesFile(list);
        }

        [Test]
        public void BuyMsg_ComesFromItsRange()
        {
            var lines = new NpcBarterLines(Mes((1100, "I'll give you %d for it."), (800, "That's %d coins.")));
            Assert.AreEqual("I'll give you %d for it.", lines.BuyMsg());
            Assert.AreEqual("That's %d coins.", lines.SellMsg());
            Assert.IsNull(lines.WontBuyMsg()); // 1200–1299 empty → caller falls back
        }

        [Test]
        public void OnlyTheGeneratedTableExpandsNames()
        {
            var dlg = new DialogScript(new SortedDictionary<int, DialogLine>
            {
                { 12010, new DialogLine(12010, " @pcname@ ", "", 0, "", 0, "") },
            });
            MesFile mes = Mes((800, "Hello @pcname@"), (1100, "table"));
            var male = new NpcBarterLines(mes, dlg, listener: "Henry");
            Assert.AreEqual("Hello Henry", male.SellMsg());
            Assert.AreEqual(" @pcname@ ", male.BuyMsg());
            Assert.AreEqual("", new NpcBarterLines(mes, dlg, pcIsMale: false).BuyMsg());
        }

        [Test]
        public void OverrideDlgLine_WinsOverTheTable()
        {
            // dialog_copy_npc_override_msg: buy range 1100 → override line 1100/100 + 11999 = 12010.
            var dlg = new DialogScript(new SortedDictionary<int, DialogLine>
            {
                { 12010, new DialogLine(12010, "Fer you? %d coins.", "Fer the lady? %d coins.", 0, "", 0, "") },
            });
            MesFile mes = Mes((800, "table line %d"), (1100, "table buy %d")); // 1100 must LOSE to the override
            var male = new NpcBarterLines(mes, dlg, pcIsMale: true);
            var female = new NpcBarterLines(mes, dlg, pcIsMale: false);
            Assert.AreEqual("Fer you? %d coins.", male.BuyMsg());
            Assert.AreEqual("Fer the lady? %d coins.", female.BuyMsg()); // NPC-line gender variant (text2)
            Assert.AreEqual("table line %d", male.SellMsg());            // no override line for 800 → table
        }

        [Test]
        public void FormatPrices_FillsPlaceholdersInOrder()
        {
            Assert.AreEqual("I'd pay 40, but I only have 25 coins.",
                NpcBarterLines.FormatPrices("I'd pay %d, but I only have %d coins.", 40, 25));
            Assert.AreEqual("100% sure: 7 coins.", NpcBarterLines.FormatPrices("100%% sure: %d coins.", 7));
            Assert.AreEqual("no placeholders", NpcBarterLines.FormatPrices("no placeholders", 5));
        }
    }
}
