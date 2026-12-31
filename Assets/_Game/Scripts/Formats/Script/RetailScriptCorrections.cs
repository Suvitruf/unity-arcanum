using System;
using System.Security.Cryptography;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Quest;

namespace Arcanum.Formats.Script
{
    /// <summary>Stock 1.0.7.4 script records only. Keep the VM and the raw readers independent of module content.</summary>
    internal sealed class RetailScriptCorrections
    {
        private const string Myrth = "maps/arcanum1-024-fixed/g_31f152a3_49aa_42d2_9f10_5dcc49bc47c1.mob";
        private const string MyrthDigest = "F542A132255E226BEE0E3249A64793060C324D99498B7BCFC49799ADE1BEB273";
        private const string Molly = "maps/arcanum1-024-fixed/g_190327f9_0f29_11d4_8f1d_00e02920220c.mob";
        private const string MollyDigest = "F19B7833CCC17B71F5B87EDACA9B9BCFAFAC8A9E27BA1ACD6F64935A617A1EDD";
        private const string Vollinger = "maps/arcanum1-024-fixed/g_6d349471_0244_4b41_9927_df1bd8843a3a.mob";
        private const string VollingerDigest = "CD3C53FD73048FEFE0C882DBA3B66ED4C8C8A423F57EBD9DCE78FEB70D98B8D5";
        private bool _hasMollyDeath;
        private bool _hasVollingerReturn;
        private ScriptFile _stillwaterDeath;
        private ScriptFile _myrthDeath;
        private bool _restoredAward;

        internal static bool Matches(byte[] bytes, string expected)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") == expected;
        }

        /// <summary>A death script that counts its victims: one who is raised and falls again is not another one. Flag 1
        /// of the death slot belongs to the victim and is saved with it.</summary>
        private static void CountOnce(ScriptFile file)
        {
            foreach (ScriptCondition entry in file.Entries)
                foreach (ScriptAction action in new[] { entry.Action, entry.Els })
                    if (action.Type == (int)Sat.Goto) action.OpValue[0] += 2;
            ScriptCondition counted = Unconditional(Sat.ReturnAndRunDefault);
            counted.Type = (int)Sct.LocalFlag;
            counted.OpType[0] = (byte)Svt.Number;
            counted.OpValue[0] = 1;
            ScriptCondition mark = Unconditional(Sat.SetLocalFlag);
            mark.Action.OpType[0] = (byte)Svt.Number;
            mark.Action.OpValue[0] = 1;
            file.Entries.Insert(0, mark);
            file.Entries.Insert(0, counted);
        }

        private static ScriptCondition Unconditional(Sat action)
            => new ScriptCondition
            {
                Type = (int)Sct.True,
                Action = new ScriptAction { Type = (int)action },
                Els = new ScriptAction { Type = (int)Sat.DoNothing },
            };

        internal ScriptFile Read(int number, byte[] bytes)
        {
            ScriptFile file = ScriptReader.Read(bytes);
            switch (number)
            {
                case 1037 when Matches(bytes, "856B70AA9642CCE2350E1F5CCB66C68BC3E7D44F96374B20DEE3328EC8D3FD10"):
                    // RB-46. Bates tests and sets temporary variable 5 across two different death events.
                    // Use the death slot's persistent flag 5, leaving entry numbers and the delayed call intact.
                    ScriptCondition guard = file.Entries[0];
                    guard.Type = (int)Sct.LocalFlag;
                    guard.OpType[0] = (byte)Svt.Number;
                    ScriptAction mark = file.Entries[1].Action;
                    mark.Type = (int)Sat.SetLocalFlag;
                    mark.OpType[0] = (byte)Svt.Number;
                    break;
                case 1043 when Matches(bytes, "F81C31405ED8CB8D2E84E0E40E6EEE2BAF5599097E999173FB2D59C87112AC73"):
                    // RB-59. Talked into leaving, Lukan has given his fate point and set flag 1015. The gang's death gave
                    // another. The point is now for a fight alone.
                    ScriptCondition award = file.Entries[3];
                    award.Type = (int)Sct.Eq;
                    award.OpType[0] = (byte)Svt.GlFlag;
                    award.OpValue[0] = 1015;
                    award.OpType[1] = (byte)Svt.Number;
                    award.OpValue[1] = 0;
                    CountOnce(file);
                    break;
                case 1140 when Matches(bytes, "4EED18FD2CAEA9C16CB0DB063EBEE4FE086645720FFF4B55424C17B5D3AC3937"):
                    // Lloyd Gurloes' pure-ore favour creates proto 6051 (an Axe) instead of 6071, the
                    // Fine Steel Dagger his dialog promises ("I might be obliged to make you a dagger").
                    file.Entries[5].Action.OpValue[0] = 6071;
                    break;
                case 1105 when Matches(bytes, "12C1BF21A6A032014DE2EA71FF5CDF878C01081AC2367AAD339BDFDA8FFE4EA1"):
                    // RB-68. Kerghan has agreed to rest, and the script gives him the shape he fights in (27368) for his
                    // last five seconds. It attacks on sight and raises slaves. The three effects that follow are those
                    // of script 2867, which gives him back his own shape, 27367.
                    file.Entries[80].Action.OpValue[0] = 27367;
                    break;
                case 1670 when Matches(bytes, "F9E2090C7C63B1A153AC562939316FEED92A7517C91482A4ABAD486A0533A703"):
                    // RB-45. Mrs Morgan's two death replies require 2278 and state 5. Only settle an active job.
                    var settle = new ScriptCondition
                    {
                        Type = (int)Sct.PcQuestState,
                        Action = new ScriptAction { Type = (int)Sat.SetPcQuestState },
                        Els = new ScriptAction { Type = (int)Sat.DoNothing },
                    };
                    settle.OpType[0] = settle.Action.OpType[0] = (byte)Sfo.Player;
                    settle.OpType[1] = settle.Action.OpType[1] = (byte)Svt.Number;
                    settle.OpValue[1] = settle.Action.OpValue[1] = 1112;
                    settle.OpType[2] = settle.Action.OpType[2] = (byte)Svt.Number;
                    settle.OpValue[2] = (int)QuestState.Accepted;
                    settle.Action.OpValue[2] = (int)QuestState.OtherCompleted;
                    file.Entries.Insert(1, settle);
                    break;
                case 1762 when Matches(bytes, "E472A6EC18E8BDAFB685BFE867F4DA48F06B7A4C52F2631A8E31BBA37218E770"):
                    // RB-54. Local flag 4 marks a customer of Beauty 6 or less, who pays more and is not offered one of
                    // the jobs. It was never cleared again.
                    ScriptAction comely = file.Entries[1].Els;
                    comely.Type = (int)Sat.ClearLocalFlag;
                    comely.OpType[0] = (byte)Svt.Number;
                    comely.OpValue[0] = 4;
                    break;
                case 1825 when Matches(bytes, "C2AB12D37DE7046E0B6D30D47061E2333A073999C404E9F9A6150FF6ABB981F6"):
                    // RB-40. The blows Dog takes are this script calling itself every three seconds. A dead tormentor only
                    // left out the kick he is seen to make. Now he stops.
                    ScriptAction kick = file.Entries[10].Action;
                    kick.Type = (int)Sat.Goto;
                    kick.OpType[0] = (byte)Svt.Number;
                    kick.OpValue[0] = 21;
                    break;
                case 1827 when Matches(bytes, "B760DB9AFD75225A9CF1DEF798AF029021F7BE3412749C7A541F6116BCDAF584"):
                    // RB-40. Every way out of the talk with Dog's tormentor sets flag 2368 and gives Dog to the player. His
                    // death without a talk did neither. His heartbeat now takes the death slot too and sets the flag there.
                    file.Entries[0].Action.OpValue[0] += 2;
                    ScriptCondition dead = Unconditional(Sat.Goto);
                    dead.Type = (int)Sct.ObjIsDead;
                    dead.OpType[0] = (byte)Sfo.Attachee;
                    dead.Action.OpType[0] = (byte)Svt.Number;
                    dead.Action.OpValue[0] = file.Entries.Count + 2;
                    ScriptCondition onDeath = Unconditional(Sat.ChangeScript);
                    onDeath.Action.OpType[0] = (byte)Sfo.Attachee;
                    onDeath.Action.OpType[1] = onDeath.Action.OpType[2] = (byte)Svt.Number;
                    onDeath.Action.OpValue[1] = (int)Sap.Dying;
                    onDeath.Action.OpValue[2] = 1827;
                    ScriptCondition over = Unconditional(Sat.AssignNum);
                    over.Action.OpType[0] = (byte)Svt.GlFlag;
                    over.Action.OpValue[0] = 2368;
                    over.Action.OpType[1] = (byte)Svt.Number;
                    over.Action.OpValue[1] = 1;
                    file.Entries.Insert(0, onDeath);
                    file.Entries.Insert(0, dead);
                    file.Entries.Add(over);
                    file.Entries.Add(Unconditional(Sat.ReturnAndRunDefault));
                    break;
                case 2972 when Matches(bytes, "6E990A47142CC8D7E57B941D277CBC812FE2400E42FED97B177FB39C962A73E0"):
                    // RB-49. The gate of Kerghan's castle opens when its two guards are dead.
                    CountOnce(file);
                    break;
                case 2249 when Matches(bytes, "D5C5DF4C6B2B209BD4DDA6399A77737DD20CAD1D53E8E9D1B11EAE4E7838CCE7"):
                    // RB-51. The ladder at the entrance of the trap master's maze counted as its end. The passage at the
                    // end (2536) gives the credit and leads back to the ladder.
                    file.Entries[0].Action.Type = (int)Sat.DoNothing;
                    break;
                case 30294 when Matches(bytes, "1E2CBB82C832CCC68E1D5EEA4C7334422EAB09A11589F9B119A1C3449EA33C99"):
                    // RB-56. The Dark Helm comes off through line 6 of 30293, the end of the loop that gives its effects.
                    // The loop that takes them back starts at line 7, so each wearing left its aptitude behind.
                    file.Entries[1].Action.OpValue[2] = 7;
                    break;
                case 2911 when Matches(bytes, "74A348A62E047D00EA36F8DE23AD2742F9BA1FA0AF62918A4F5DEA1CE0D9E29D"):
                    // RB-40. With his tormentor gone (flag 2368) Dog answers with the reply that calls him along (30/31).
                    ScriptCondition saved = Unconditional(Sat.Goto);
                    saved.Type = (int)Sct.Eq;
                    saved.OpType[0] = (byte)Svt.GlFlag;
                    saved.OpValue[0] = 2368;
                    saved.OpType[1] = (byte)Svt.Number;
                    saved.OpValue[1] = 1;
                    saved.Action.OpType[0] = (byte)Svt.Number;
                    saved.Action.OpValue[0] = 4;
                    file.Entries.Insert(6, saved);
                    break;
                case 2023 when Matches(bytes, "DA1B450B8F9138C7BC1AFA795B845EF48C608BDDCD6CBA74357DECEBAF2C0EB7"):
                    // RB-74. Raised in the cellar and let go, Virgil promises to wait outside the Panarii Temple. Script
                    // 3002 moves him there, but the only record that attaches it is a stand-in that destroys itself.
                    // Attach it here, next to his dialog (entry 6) and first heartbeat (entry 7).
                    ScriptCondition heartbeat = file.Entries[7];
                    var promise = new ScriptCondition
                    {
                        Type = (int)Sct.True,
                        Action = new ScriptAction { Type = (int)Sat.ChangeScript },
                        Els = new ScriptAction { Type = (int)Sat.DoNothing },
                    };
                    Array.Copy(heartbeat.Action.OpType, promise.Action.OpType, 3);
                    promise.Action.OpValue[1] = (int)Sap.Heartbeat;
                    promise.Action.OpValue[2] = 3002;
                    file.Entries.Insert(8, promise);
                    // Two of the script's jumps lead past the new entry: to the other name (12) and to the end (15).
                    foreach (ScriptAction jump in new[] { file.Entries[0].Els, file.Entries[2].Action, file.Entries[3].Els, file.Entries[13].Els })
                        jump.OpValue[0]++;
                    break;
                case 1199:
                    if (Matches(bytes, "3CC2699D041FCD9E8457F310F6FE2A5919E0EE446CA74928A778516461E35541")) _stillwaterDeath = file;
                    break;
                case 1537 when Matches(bytes, "AF8FD3CF89F3F05C60D244D63D491D7AAAAE1691E5F5389BC6F45DC936E2091E"):
                    // RB-75. Two of the three officials with a bribe in Caladon castle fell silent once the player had promised to
                    // think it over. Their jump leads past the end. The third (1538) says his reminder at line 6.
                    file.Entries[3].Action.OpValue[0] = 6;
                    break;
                case 1539 when Matches(bytes, "AC2B0F2EE34FD51BA92A8E063E74150B66A97E813164298ED64CBCA710CB6E50"):
                    // The test of Haggle at line 15 follows a line that sends everybody away.
                    file.Entries[3].Action.OpValue[0] = 6;
                    file.Entries[13] = Unconditional(Sat.Goto);
                    file.Entries[13].Action.OpType[0] = (byte)Svt.Number;
                    file.Entries[13].Action.OpValue[0] = 15;
                    break;
                case 1680 when Matches(bytes, "D99BA5130CAAA8E3254DCF0F92EE204E49284092A87778385C5BAA5E106B9816"):
                    // RB-65. In Stillwater Druella leaves with her first words (345), but her effect on the player stayed.
                    ScriptCondition farewell = file.Entries[19];
                    file.Entries[19] = Unconditional(Sat.Goto);
                    file.Entries[19].Action.OpType[0] = (byte)Svt.Number;
                    file.Entries[19].Action.OpValue[0] = file.Entries.Count;
                    file.Entries.Add(file.Entries[17]);
                    file.Entries.Add(farewell);
                    file.Entries.Add(file.Entries[18]);
                    break;
                case 2273:
                    _hasVollingerReturn = Matches(bytes, "81B1A741E82FF920CF17075F7C018178C785052D6F538CDD4CC1186411D340FF");
                    break;
                case 2277 when Matches(bytes, "DD56D6431FEE8A49F4A48C5C843A66532F27823FFCBDD6C18B2A9958B5066D1C"):
                    // RB-41. The raised Waromon asks whether the two have met, where every other companion asks whether they
                    // travel together. They always have, so the lizard man thanked the player and was never asked back.
                    file.Entries[1].Type = (int)Sct.ObjFollowingPc;
                    break;
                case 1969:
                    _hasMollyDeath = Matches(bytes, "730F19CBF3D47A61AA1B1649ED9E3DF5A297E0379280D27F6190DDC46C24F46D");
                    break;
                case 2185:
                    if (Matches(bytes, "B24A24133C55227E54F76699D082FC1C8B9E5236B483DD5E1932583D4924CD63")) _myrthDeath = file;
                    break;
            }
            return file;
        }

        // RB-44. The unused Myrth script has the quest check and village counter, but lacks the
        // final fate award from 1199. Keep it even for deaths without a triggerer. Check the actual
        // placement bytes as the map is read, so a changed mob or either changed script opts out.
        internal void ApplyPlacement(string path, byte[] bytes, ObjectInstance obj)
        {
            // RB-50. Molly Williamson's own death script fails Stringy Pete's task and lays the curse on her killer.
            // Nothing carries it in the original, and the task stays open for ever.
            if (_hasMollyDeath && obj.DyingScriptNum == 0 && string.Equals(path, Molly, StringComparison.OrdinalIgnoreCase)
                && Matches(bytes, MollyDigest))
            {
                obj.DyingScriptNum = 1969;
                obj.ScriptAttachments?.Add(new ObjectScriptAttachment { AttachmentPoint = (int)Sap.Dying, Number = 1969 });
                return;
            }

            // RB-41. The conversation of the raised Vollinger also stands where the spell asks for leave to raise the
            // body. For a dead one it ends without the default, which refuses, so nobody ever brought Vollinger back.
            if (_hasVollingerReturn && obj.ResurrectScriptNum == 2273 && string.Equals(path, Vollinger, StringComparison.OrdinalIgnoreCase)
                && Matches(bytes, VollingerDigest))
            {
                obj.ResurrectScriptNum = 0;
                obj.ScriptAttachments?.RemoveAll(s => s.AttachmentPoint == (int)Sap.Resurrect);
                return;
            }

            if (_myrthDeath == null || _stillwaterDeath == null || !string.Equals(path, Myrth, StringComparison.OrdinalIgnoreCase)
                || !Matches(bytes, MyrthDigest)) return;
            ObjectScriptAttachment slot = obj.ScriptAttachments?.Find(s => s.AttachmentPoint == (int)Sap.Dying);
            if (slot == null || slot.Number != 1199) return;
            obj.DyingScriptNum = slot.Number = 2185;
            if (_restoredAward) return;

            var award = new ScriptCondition
            {
                Type = (int)Sct.GlobalFlag,
                Action = _stillwaterDeath.Entries[6].Action,
                Els = new ScriptAction { Type = (int)Sat.DoNothing },
            };
            award.OpType[0] = (byte)Svt.Number;
            award.OpValue[0] = _stillwaterDeath.Entries[5].OpValue[0];
            _myrthDeath.Entries.Insert(6, award);
            _myrthDeath.Entries[2].Els.OpValue[0] = 7; // village still populated, skip to the displaced return
            _restoredAward = true;
        }
    }
}
