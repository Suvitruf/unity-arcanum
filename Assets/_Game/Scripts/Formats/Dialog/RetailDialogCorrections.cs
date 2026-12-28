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
            [1292] = "A428301498FBB9DF4F569516FF429729A1CFEA835C0E7430C87B40BF36BD42D8",
            [1306] = "B1B5E756796DA4B10310462925F727B50A29F8B131AE22C98FDA26D9803E4611",
            [1307] = "AE269B17C5EFC39E11EA75689BF4F6552C0E3E4FC25C87994887D605A2F97963",
            [1381] = "05F2FD8D540F3E9BBDC7A586E763D284E36C6DF0E39733E18AAA99B0623D077D",
            [1471] = "B8A05A0621B6936EA0F2A5564D2691C29804A3E868B8950E69A78E83463803B8",
            [1481] = "6EFBAB5A997C7325DB415AA4D2590CE2AD26C998846D664FE0289B7DED6C678B",
            [1680] = "5E18AEF53487568026244FC49AE938E608566817FB18C96645BDA081959AB266",
            [1712] = "2D28BCA1115715D04E50E53FE3C6E4167C82B079E798EB2AEC349BEFEFF326BC",
            [1749] = "D484BB1B4521575706DF7D0248D331F668A410D657796DAEDDE1B09085EAD8FF",
            [1842] = "DBBDA115723131B09A9699C49AF4353A3909ED653B2FE260780BE44E300048CF",
            [1869] = "98E33D99137DF72614AFC56F0EEBDFC768DF7DB786631179B3BCC3B55B0B4238",
            [1874] = "5E197256601F09589C25C42DEFD739DC20919522980C86EC8BE47D5C53D07FF8",
            [1916] = "ECE1D08B37915C4201245305961D609EBC4CE9D818CFF9AAFC4887902C2E7D49",
            [1940] = "184C197BC5FB890F13430C9095C48B35D8DD1CD9313B3712BF9519126D00F33F",
            [1970] = "92589ABAA9F73F5B75C5FEED320DDE79B59485D6D04624CF60B4C63B849F46AE",
            [1971] = "56C469699E4BA9B913F336BB447DF233A6F0B99BC0EACAA5C192E3B7070D6792",
            [1972] = "C23175D5CE7B29B57EA0477B4A35C9726212B012506B49056C0120778E9302D2",
            [1973] = "0ADD3049D4F32302CDEC630BD615F93AEAA157440B4B6F42C81518019E5817AA",
            [1974] = "A868FFA2811951476258BFBB11740EF08F2FEAD5A317E289B8B317F3BA096C75",
            [1975] = "7839E9634450863E890CE8FAD88132BDEFA3EB99173EBBC6BD94DE3A68B7C622",
            [1976] = "7BA41B25F58F47461ED97CFB0406B703F178949BB8C0DF66BF4D42FECFD7A96F",
            [1977] = "A2DFD817BD35CEE796A912D4AD34BC9EF0A130BC82F4E4497840F51182157895",
            [1978] = "8968D7D7A7EBEE466191B08420DCFEF3B0304F32AC8500E41F836AAE3C043282",
            [1979] = "66685F2C21E489B4AF66062E69D391A264489EBDAF3CFA62BB2B83FB3360FD35",
            [1980] = "C5F25B1DE112ABC1FFBF9F7FAC641F5A8C69DCEF324095B9505388F4F79561E6",
            [1981] = "E841B923A581E1FA9A1E41EE12028F90618A7D43735FD8FB0F2A800C722B2E86",
            [1982] = "0ACD5F45AA685301E48755A223806D24A0D9552D820925EB95E7584EA80494C9",
            [1983] = "886438E4A75D199FF820667E0391336126D842EAED0A6438A657AC479B208C2A",
            [1984] = "50AC09E8B14CB55403BFFC52CCE4500388E5014424E8281C97B9738E6D1C3A47",
            [1985] = "91E077DC8098631EE607D28CB4740DF9BB293CE21B6B56E88AE3DAB7655EB63B",
            [2461] = "C1B047B7D812348C15D0ECA0A52C482FA17DA6380BA04315E33596041201C89A",
            [2635] = "372C7A109D01D43A995E386BD533628A5EF9458E775A46BCF9A187CF272A93E6",
            [2701] = "EE319F2EB5575D6674DEC99A3994010A5BC441CE5E607F5F4AF4C7A54939F4EA",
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

            // RB-52, RB-73. The masters of Tulla looked at the aptitude alone. The trial then gave the
            // title without the mastery. Flag 2615 is a trial passed at any college.
            void OfferMasteryOnce(int college, params int[] ids)
            {
                foreach (int id in ids)
                {
                    string test = $"sc{college} 5, gf2615 0";
                    Edit(id, test: string.IsNullOrEmpty(lines[id].Test) ? test : lines[id].Test + ", " + test);
                }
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
                case 1140: // RB-08. The quest and its state share one operand.
                    Edit(125, effect: "qu1036 1");
                    break;
                case 1269: // RB-43. Prefer 185 when the priest asked first. Pete checks 2435 and settles 1055 at 276.
                    foreach (int id in new[] { 57, 63, 158, 159 })
                        Edit(id, test: lines[id].Test + ", qu1151 0");
                    break;
                case 1292: // RB-55. The bouncer has told who Rorry Limes is.
                    Edit(5, test: "gf2268 1, lf2 0");
                    Edit(90, effect: "lf2 1");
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
                case 1471: // RB-15. Require the fee that the training takes.
                    Edit(205, test: "$$500");
                    break;
                case 1481: // RB-09. The quest and its state share one operand.
                    Edit(181, effect: "qu1096 1");
                    break;
                case 1749: // RB-16. The trip script at 32 only performs the transition.
                    foreach (int id in new[] { 687, 689, 692, 693 })
                        Edit(id, effect: "$$-5000");
                    break;
                case 1712: // RB-74. Back in the party he is not expected at the temple any more.
                    Edit(61, effect: "gf2738 0");
                    break;
                case 1680: // RB-65. Druella leaves in anger through lines 15-17 of her script, which take her effect back.
                    foreach (int id in new[] { 334, 335, 336, 337 })
                        Edit(id, target: -15, effect: "re 20, lf 6 1, qu 1114 6, rp -1074");
                    break;
                case 1842: // RB-06. Same exact story state as 325.
                    Edit(326, test: lines[325].Test);
                    break;
                case 1869: // RB-41. Back from the dead, Magnus takes his own conversation up again at line 10, as the others do.
                    Edit(6, target: -10);
                    foreach (int id in new[] { 2, 3, 8, 9 })
                        Edit(id, effect: "lf30 1, jo 0 5");
                    break;
                case 1874: // RB-41. The script asks for flag 30, as with the others.
                    foreach (int id in new[] { 2, 3, 8, 9 })
                        Edit(id, effect: "lf30 1, jo 0 5");
                    break;
                case 2461: // RB-41. Dante had joined and asked at once whether he should.
                    foreach (int id in new[] { 11, 12 })
                        Edit(id, target: -10);
                    break;
                case 1916: // RB-47. The final speech quells the rumor before paying XP.
                    foreach (int id in new[] { 21, 22 })
                        Edit(id, test: lines[id].Test + ", rq -2159");
                    break;
                case 1940: // RB-21. Botched 1138 already has its own hostile greeting.
                    foreach (int id in new[] { 8, 20 })
                        Edit(id, test: lines[id].Test + ", qb1138 5");
                    break;
                case 1975: // RB-52. The master of Water asked about Divination, college 1.
                    Edit(2, test: "lf1 0, sc5 -4");
                    Edit(3, test: "lf1 0, gf2411 0, sc5 5");
                    Edit(7, test: "lf1 1, gf2411 0, sc5 5");
                    OfferMasteryOnce(5, 341, 416, 418);
                    break;
                case 1979: // RB-52, RB-73. As the other masters of Tulla.
                    OfferMasteryOnce(9, 20, 41, 53, 102, 103);
                    break;
                case 1984: // RB-52, RB-73. As the other masters of Tulla.
                    OfferMasteryOnce(14, 20, 39, 49, 95, 96, 126);
                    break;
                case >= 1970 and <= 1985: // RB-52, RB-73. The masters of Tulla offer the trial once, for the whole college.
                    OfferMasteryOnce(number - 1970, 20, 39, 49, 96, 97);
                    break;
                case 2635: // RB-10. Match line 9. Flag 2586 identifies the sister as recipient.
                    foreach (int id in new[] { 9, 244, 254, 264 })
                        Edit(id, test: "lf1 1, qu1152 4, gf2586 0");
                    break;
                case 2701: // Torian Kel's only recording in this talk fits this line alone, which does not name it.
                    Edit(1, test: "1");
                    break;
            }
            return new DialogScript(lines);
        }
    }
}
