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
        private ScriptFile _stillwaterDeath;
        private ScriptFile _myrthDeath;
        private bool _restoredAward;

        internal static bool Matches(byte[] bytes, string expected)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") == expected;
        }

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
                case 1199:
                    if (Matches(bytes, "3CC2699D041FCD9E8457F310F6FE2A5919E0EE446CA74928A778516461E35541")) _stillwaterDeath = file;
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
