using System.Collections.Generic;
using System.IO;
using Arcanum.Formats.Script;

namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// Corrections to the 1.0.7.4 dialog records. Each digest covers the control fields of the
    /// entire dialog in source order. Translations can replace speech without changing the rules.
    /// Raw DlgReader.Read remains available for comparisons. See documentation/dialog.md.
    /// </summary>
    internal static class RetailDialogCorrections
    {
        private static readonly Dictionary<int, string> RuleDigests = new Dictionary<int, string>
        {
            [1009] = "5850015A8989E678BE0E2283D8080C75AC6E4149AC0912892BF50738FF6DAFED",
            [1012] = "C880873CD8413717B5B3E788F129107688818D9F0B85605E7F46AC0540DF973D",
            [1013] = "B8E4CE78D7A5A6203A4AF45C7E3D870D16692995FAD6B39F0C2CF727B554FB52",
            [1046] = "FA6DB7855BBD86586D56173965DC3BD17AD12A32281FC3A502513BF1C1A6E771",
            [1047] = "2D102CCD86DF0D3432FFDB3AB90ADB3C211DBC689474895E926AD888C9727255",
            [1054] = "583D6F4814476681D987EED8A819C6A008715944F3450D6F74B3C08C9BBB06A9",
            [1060] = "C5F9242D89E14A9DABD5638E614C612F34418C6486884606816177CA0695B5ED",
            [1066] = "4824501D1140E5B7C06392AFFDC32A41571E34B15213AA9730D7B5109747C154",
            [1074] = "80803C4D21C18873266C5A1084B45E0E8B9F1CBB8390CA25785865B074E04E9D",
            [1076] = "15BD6B721D1964A01F51A821263AAE447796CDAFA92C1307C541D044553DB097",
            [1079] = "87F55FAFE58586BBFBC54F4BC90612730138E55D755FDF371B0B18BBC2A13D64",
            [1090] = "A5CAC9B57C50912461FE33D5334879E30397EAB5B0D7440A7D540A726D812621",
            [1105] = "6A19B5A6077FA1DD690FD0101BB4098939A8ED40BD1DF23022AE8CA7EE40E4F1",
            [1140] = "53D1AE3573570297C39B3D72FC7881FE14FC709B9ACF939F0F2742796FC2C716",
            [1269] = "54541D16BF5B17B585E48C52838639C009897DB0A4611D31BBEFBD1BFDAC4A3A",
            [1306] = "B1B5E756796DA4B10310462925F727B50A29F8B131AE22C98FDA26D9803E4611",
            [1307] = "AE269B17C5EFC39E11EA75689BF4F6552C0E3E4FC25C87994887D605A2F97963",
            [1381] = "05F2FD8D540F3E9BBDC7A586E763D284E36C6DF0E39733E18AAA99B0623D077D",
            [1471] = "B8A05A0621B6936EA0F2A5564D2691C29804A3E868B8950E69A78E83463803B8",
            [1481] = "6EFBAB5A997C7325DB415AA4D2590CE2AD26C998846D664FE0289B7DED6C678B",
            [1749] = "D484BB1B4521575706DF7D0248D331F668A410D657796DAEDDE1B09085EAD8FF",
            [1842] = "DBBDA115723131B09A9699C49AF4353A3909ED653B2FE260780BE44E300048CF",
            [1916] = "ECE1D08B37915C4201245305961D609EBC4CE9D818CFF9AAFC4887902C2E7D49",
            [1940] = "184C197BC5FB890F13430C9095C48B35D8DD1CD9313B3712BF9519126D00F33F",
            [2635] = "372C7A109D01D43A995E386BD533628A5EF9458E775A46BCF9A187CF272A93E6",
        };

        internal static DialogScript Read(int number, byte[] bytes)
        {
            if (!RuleDigests.TryGetValue(number, out string expected)) return DlgReader.Read(bytes);
            using var rules = new MemoryStream();
            using var writer = new BinaryWriter(rules);
            var lines = DlgReader.ReadLines(bytes, writer);
            if (!RetailScriptCorrections.Matches(rules.ToArray(), expected)) return new DialogScript(lines);

            void Edit(int id, string test = null, int? target = null, string effect = null)
            {
                DialogLine line = lines[id];
                lines[id] = new DialogLine(id, line.Text, line.Text2, line.Iq, test ?? line.Test,
                    target ?? line.Target, effect ?? line.Effect);
            }

            switch (number)
            {
                case 1009: // RB-22. The final speech landed in the numeric destination field.
                    Edit(361, effect: "re -10, fl 370");
                    break;
                case 1012: // RB-03. Met is already true after leaving before the introduction.
                    Edit(2, test: "lf6 0");
                    Edit(121, target: 125);
                    break;
                case 1013: // RB-39. The same admission check as Dante's original jo 0.
                    Edit(314, effect: "uw 0 270");
                    break;
                case 1046: // RB-05. Allow a return from saves that already missed flag 5.
                    Edit(8, test: "me 1, lf6 0, lf14 0");
                    Edit(260, effect: "lf5 1");
                    break;
                case 1047: // RB-01 and RB-11. Mirror the first ring offer and the one-time report at 495.
                    Edit(601, test: "in 2804");
                    Edit(602, test: "ni 2804");
                    Edit(765, effect: "re +10, lf7 1");
                    Edit(845, effect: "lf7 1");
                    break;
                case 1054: // RB-14. The identified ring leads to Bates, who closes 1012 at 440.
                    Edit(50, effect: lines[50].Effect + ", qu1012 2");
                    break;
                case 1060: // RB-02. Match the first offer at 232 on all four return paths.
                    foreach (int id in new[] { 259, 274, 284, 290 })
                        Edit(id, test: "qu1040 0, qb1041 1");
                    foreach (int id in new[] { 260, 275, 285, 291 })
                        Edit(id, test: "qu1040 1, qb1041 1");
                    break;
                case 1066: // RB-19. Thorvald 676/677, strength 14/15.
                case 1076: // RB-42. Myrth 270, beauty 14.
                    return new DialogScript(lines, allowStatTests: true);
                case 1074: // RB-04. The regular branch updates the quest, including both hand-ins.
                    Edit(899, effect: "qu1046 1");
                    Edit(900, effect: "qu1046 2");
                    Edit(904, effect: "qu1046 4");
                    break;
                case 1079: // RB-12 and RB-13. Require the pelt at resale and charge for the key.
                    Edit(83, test: "lf15 1, gf1095 0, $$2750");
                    Edit(84, test: "lf16 1, gf1095 0, $$2500");
                    Edit(85, test: "lf17 1, gf1095 0, $$2250");
                    Edit(93, test: "in 5613, lf5 1");
                    Edit(339, effect: "$$-1250");
                    Edit(341, effect: "$$-1250");
                    break;
                case 1090: // RB-17. Both reports reach 206. The exit sets flag 9 and prevents another hand-in.
                    Edit(275, effect: lines[189].Effect);
                    break;
                case 1105: // RB-37. Commit to the alliance only on crossing, including older quest saves.
                    Edit(415, effect: "gf2632 1");
                    Edit(417, effect: "gf2632 1");
                    break;
                case 1140: // RB-08
                    Edit(125, effect: "qu1036 1");
                    break;
                case 1269: // RB-43. Prefer 185 when the priest asked first. Pete checks 2435 and settles 1055 at 276.
                    foreach (int id in new[] { 57, 63, 158, 159 })
                        Edit(id, test: lines[id].Test + ", qu1151 0");
                    break;
                case 1306: // RB-18. Accept on reconsideration as on the initial offer.
                    Edit(65, effect: "qu1069 2");
                    Edit(70, effect: "qu1069 2");
                    break;
                case 1307: // RB-07. Missing flag value defaults to zero.
                    Edit(3, test: "gf2125 1");
                    Edit(6, test: "gf2125 1");
                    break;
                case 1381: // RB-23. The two insults address a different speaker race.
                    Edit(154, test: "ra -2");
                    Edit(155, test: "ra 2");
                    Edit(568, effect: "uw 0 554"); // RB-39. Jormund also joins through jo 0.
                    break;
                case 1471: // RB-15
                    Edit(205, test: "$$500");
                    break;
                case 1481: // RB-09
                    Edit(181, effect: "qu1096 1");
                    break;
                case 1749: // RB-16. The trip script at 32 only performs the transition.
                    foreach (int id in new[] { 687, 689, 692, 693 })
                        Edit(id, effect: "$$-5000");
                    break;
                case 1842: // RB-06. Same exact story state as 325.
                    Edit(326, test: lines[325].Test);
                    break;
                case 1916: // RB-47. The final speech quells the rumor before paying XP.
                    foreach (int id in new[] { 21, 22 })
                        Edit(id, test: lines[id].Test + ", rq -2159");
                    break;
                case 1940: // RB-21. Botched 1138 already has its own hostile greeting.
                    foreach (int id in new[] { 8, 20 })
                        Edit(id, test: lines[id].Test + ", qb1138 5");
                    break;
                case 2635: // RB-10. Match line 9. Flag 2586 identifies the sister as recipient.
                    foreach (int id in new[] { 9, 244, 254, 264 })
                        Edit(id, test: "lf1 1, qu1152 4, gf2586 0");
                    break;
            }
            return new DialogScript(lines);
        }
    }
}
