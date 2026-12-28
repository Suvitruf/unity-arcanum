using System.Collections.Generic;
using Arcanum.Formats.Quest;
using Arcanum.Runtime.Character;

namespace Arcanum.Runtime.Saves
{
    /// <summary>
    /// Maps a live <see cref="PlayerCharacter"/> to/from its persisted <see cref="PlayerSaveData"/>. Keeps
    /// the model (gameplay) and the save shape (disk) decoupled, so either can change without the other.
    /// </summary>
    public static class PlayerSaveMapper
    {
        /// <summary>Copies persisted state into a freshly-built character (call right after construction).
        /// Pass <paramref name="game"/> to also restore global flags/vars/story state.</summary>
        public static void Apply(PlayerSaveData save, PlayerCharacter pc, GameState game = null,
            System.Func<int, Magick.Spell> resolveSpell = null)
        {
            if (save == null || pc == null) return;

            if (save.BaseStats != null) pc.Stats.LoadBaseStats(save.BaseStats);
            if (save.BasicSkills != null) pc.Skills.LoadBasic(save.BasicSkills);
            if (save.TechSkills != null) pc.Skills.LoadTech(save.TechSkills);
            if (pc.Body) pc.Body.RestorePlayerSpells(save.KnownSpells, save.SpellMastery);
            if (save.KnownSpells != null && resolveSpell != null)
                foreach (int id in save.KnownSpells) pc.Spells.Learn(resolveSpell(id));
            if (save.TechDegrees != null)
                for (int i = 0; i < save.TechDegrees.Length && i < pc.TechDegrees.Length; i++)
                    pc.TechDegrees[i] = save.TechDegrees[i];
            if (save.FoundSchematics != null)
                foreach (int schematic in save.FoundSchematics)
                    if (!pc.SchematicsFound.Contains(schematic)) pc.SchematicsFound.Add(schematic);
            pc.Stats.HpPts = save.HpPoints;
            pc.Stats.FatiguePts = save.FatiguePoints;
            pc.Stats.RecalculateDerived(save.Level);
            pc.Stats.HpDamage = save.HpDamage;
            pc.Stats.FatigueDamage = save.FatigueDamage;
            pc.Stats.PoisonLevel = save.PoisonLevel;
            pc.Stats.PoisonDamageSeconds = save.PoisonDamageSeconds;
            pc.Stats.PoisonRecoverySeconds = save.PoisonRecoverySeconds;
            if (pc.Body)
            {
                pc.Body.PrototypeNumber = save.PlayerPrototype;
                pc.Body.AutoLevelScheme = save.AutoLevelScheme;
                pc.Body.OriginalShapeArt = save.OriginalShapeArt;
                if (save.ArtId.HasValue) pc.Body.ArtId = save.ArtId.Value;
                // Saves written before 2026-12-25 lack the flags every creature has.
                if (save.ObjectFlags.HasValue) pc.Body.ObjectFlags = save.ObjectFlags.Value | World.WorldObject.CreatureFlags;
                if (save.SpellFlags.HasValue) pc.Body.SpellFlags = save.SpellFlags.Value;
                if (save.CritterFlags.HasValue) pc.Body.CritterFlags = save.CritterFlags.Value;
                if (save.CritterFlags2.HasValue) pc.Body.CritterFlags2 = save.CritterFlags2.Value;
            }
            SpellSaveMapper.RestoreStatus(save.Status, pc);
            pc.Gold = save.Gold;
            pc.BaseAge = save.BaseAge;
            pc.Level = save.Level;
            pc.Xp = save.Xp;
            pc.UnspentPoints = save.UnspentPoints;
            pc.RestoreAptitudePoints(save.MagickPointsBase, save.TechPointsBase);
            pc.Stats.RecalculateDerived(pc.Level);


            foreach (var kv in save.Flags) pc.Story.SetFlag(kv.Key, kv.Value);
            foreach (var kv in save.PcVars) pc.Story.SetVar(kv.Key, kv.Value);
            ApplyQuests(save, pc.Story);

            // Narrative statuses.
            pc.Story.Alignment = save.Alignment;
            pc.Story.FatePoints = save.FatePoints;
            pc.Story.ArmedFates = save.ArmedFates;
            if (save.NextGamblingRoll >= 1 && save.NextGamblingRoll <= 100) pc.Story.NextGamblingRoll = save.NextGamblingRoll;
            if (save.Reputations != null)
                for (int i = 0; i < save.Reputations.Length; i++)
                    pc.Story.AddReputation(save.Reputations[i], TimeAt(save.ReputationTimes, i));
            if (save.Blessings != null)
                for (int i = 0; i < save.Blessings.Length; i++)
                    pc.Story.AddBlessing(save.Blessings[i], TimeAt(save.BlessingTimes, i));
            if (save.Curses != null)
                for (int i = 0; i < save.Curses.Length; i++)
                    pc.Story.AddCurse(save.Curses[i], TimeAt(save.CurseTimes, i));
            if (save.KnownAreas != null) foreach (int a in save.KnownAreas) pc.Story.MarkAreaKnown(a);
            pc.Story.LastKnownArea = save.LastKnownArea; // after the loop: marking sets it
            // intgame_save (0x54A1A0) writes the art of the primary buttons, so their lights come back.
            pc.Story.MapButtonLit = save.MapButtonLit; // after the loop: marking an area lights it
            pc.Story.CharacterButtonLit = save.CharacterButtonLit;
            pc.Story.InventoryButtonLit = save.InventoryButtonLit;
            if (save.Rumors != null)
                for (int i = 0; i < save.Rumors.Length; i++)
                    pc.Story.SetRumorKnown(save.Rumors[i], TimeAt(save.RumorTimes, i));
            pc.Story.Logbook = save.Logbook?.Clone() ?? new Logbook();
            pc.Story.LogbookUnread = save.LogbookUnread; // last: restoring reputations and blessings raises it

            // Global state (story state + global flags/vars) — only with a GameState.
            if (game != null)
            {
                game.SetStoryState(save.StoryState);
                foreach (var kv in save.GlobalFlags) game.SetGlobalFlag(kv.Key, kv.Value);
                foreach (var kv in save.GlobalVars) game.SetGlobalVar(kv.Key, kv.Value);
                if (save.QuelledRumors != null) foreach (int r in save.QuelledRumors) game.SetRumorQuelled(r);
                game.Newspapers.Restore(save.Newspapers, save.NewspaperCount); // no-op for a legacy save
                game.Newspapers.RotationDay = save.NewspaperDay ?? -1;
            }
        }

        /// <summary>Captures the character's current state into the save model (call before writing).
        /// Pass <paramref name="game"/> to also capture global flags/vars/story state.</summary>
        public static void Capture(PlayerCharacter pc, PlayerSaveData save, GameState game = null)
        {
            if (pc == null || save == null) return;

            var stats = new int[CritterStats.BasicCount];
            for (int i = 0; i < CritterStats.BasicCount; i++) stats[i] = pc.Stats.Base((Stat)i);
            save.BaseStats = stats;
            save.BasicSkills = pc.Skills.PackedBasic(); // engine layout: points | training << 6
            save.TechSkills = pc.Skills.PackedTech();
            save.HpPoints = pc.Stats.HpPts;
            save.FatiguePoints = pc.Stats.FatiguePts;
            save.HpDamage = pc.Stats.HpDamage;
            save.FatigueDamage = pc.Stats.FatigueDamage;
            if (pc.Body)
            {
                save.PlayerPrototype = pc.Body.PrototypeNumber;
                save.AutoLevelScheme = pc.Body.AutoLevelScheme;
                save.OriginalShapeArt = pc.Body.OriginalShapeArt;
                save.ArtId = pc.Body.ArtId;
                save.ObjectFlags = pc.Body.ObjectFlags;
                save.SpellFlags = pc.Body.SpellFlags;
                save.CritterFlags = pc.Body.CritterFlags;
                save.CritterFlags2 = pc.Body.CritterFlags2;
            }
            save.Status = SpellSaveMapper.CaptureStatus(pc);
            save.PoisonLevel = pc.Stats.PoisonLevel;
            save.PoisonDamageSeconds = pc.Stats.PoisonDamageSeconds;
            save.PoisonRecoverySeconds = pc.Stats.PoisonRecoverySeconds;
            if (pc.Spells != null)
            {
                var spellIds = new int[pc.Spells.Known.Count];
                for (int i = 0; i < spellIds.Length; i++) spellIds[i] = pc.Spells.Known[i].Id;
                save.KnownSpells = spellIds;
            }
            if (pc.Body) save.SpellMastery = pc.Body.SpellMastery;
            save.TechDegrees = (int[])pc.TechDegrees.Clone();
            save.FoundSchematics = pc.SchematicsFound.ToArray();
            save.Race = (int)pc.Race;
            if (pc.Body && Arcanum.Formats.Art.ArtId.Type(pc.Body.ArtId) == Arcanum.Formats.Art.ArtId.TypeCritter)
                save.Female = ((pc.Body.ArtId >> 27) & 1) == 0; // preserve identity while transformed into monster art
            save.Gold = pc.Gold;
            save.BaseAge = pc.BaseAge;
            save.Level = pc.Level;
            save.Xp = pc.Xp;
            save.UnspentPoints = pc.UnspentPoints;
            save.MagickPointsBase = pc.MagickPointsBaseOverride;
            save.TechPointsBase = pc.TechPointsBaseOverride;

            // Story flags, vars + quests: rewrite the saved dicts from the live story.
            save.Flags.Clear();
            foreach (var kv in pc.Story.Flags) save.Flags[kv.Key] = kv.Value;
            save.PcVars.Clear();
            foreach (var kv in pc.Story.Vars) save.PcVars[kv.Key] = kv.Value;
            save.Quests.Clear();
            save.QuestTimes.Clear();
            foreach (KeyValuePair<int, QuestRecord> kv in pc.Story.QuestJournal.Records)
            {
                if (kv.Value.State == (int)QuestState.Unknown) continue; // an untouched quest needs no record
                save.Quests[kv.Key] = kv.Value.State;
                save.QuestTimes[kv.Key] = kv.Value.Time;
            }

            save.QuestGlobal.Clear();
            foreach (KeyValuePair<int, int> kv in pc.Story.GlobalQuests.Settled) save.QuestGlobal[kv.Key] = kv.Value;
            save.Logbook = pc.Story.Logbook.Clone();
            save.LogbookUnread = pc.Story.LogbookUnread;
            save.MapButtonLit = pc.Story.MapButtonLit;
            save.CharacterButtonLit = pc.Story.CharacterButtonLit;
            save.InventoryButtonLit = pc.Story.InventoryButtonLit;

            save.Alignment = pc.Story.Alignment;
            save.FatePoints = pc.Story.FatePoints;
            save.ArmedFates = pc.Story.ArmedFates;
            save.NextGamblingRoll = pc.Story.NextGamblingRoll;
            save.Reputations = ToArray(pc.Story.Reputations);
            save.ReputationTimes = System.Array.ConvertAll(save.Reputations, pc.Story.ReputationTime);
            CaptureMarks(pc.Story.Blessings, out int[] blessIds, out long[] blessTimes);
            save.Blessings = blessIds;
            save.BlessingTimes = blessTimes;
            CaptureMarks(pc.Story.Curses, out int[] curseIds, out long[] curseTimes);
            save.Curses = curseIds;
            save.CurseTimes = curseTimes;
            save.KnownAreas = ToArray(pc.Story.KnownAreas);
            save.LastKnownArea = pc.Story.LastKnownArea;
            save.Rumors = ToArray(pc.Story.Rumors);
            save.RumorTimes = System.Array.ConvertAll(save.Rumors, pc.Story.RumorTime);

            if (game != null)
            {
                save.StoryState = game.StoryState;
                save.GlobalFlags.Clear();
                foreach (var kv in game.GlobalFlags) save.GlobalFlags[kv.Key] = kv.Value;
                save.GlobalVars.Clear();
                foreach (var kv in game.GlobalVars) save.GlobalVars[kv.Key] = kv.Value;
                save.QuelledRumors = ToArray(game.QuelledRumors);
                save.Newspapers = game.Newspapers.Snapshot();
                save.NewspaperCount = game.Newspapers.Count;
                save.NewspaperDay = game.Newspapers.RotationDay >= 0 ? game.Newspapers.RotationDay : (int?)null;
            }
        }

        // Quest records and the global quest states, restored exactly (no rules, no events). A save from
        // before the global states existed held a botched quest as the plain state 6, with the state it was
        // botched in lost: such a quest comes back botched-while-unknown (hidden in the logbook, as the
        // engine hides a quest botched before the PC heard of it), and the global states are derived from
        // the records — a finished quest is settled as completed, a botched one as botched.
        private static void ApplyQuests(PlayerSaveData save, CharacterStory story)
        {
            bool legacy = !save.HasQuestGlobal;
            QuestGlobalStates global = story.GlobalQuests;
            global.Reset();
            foreach (KeyValuePair<int, int> kv in save.Quests)
            {
                int raw = kv.Value;
                if (legacy && raw == (int)QuestState.Botched) raw = QuestLog.WithBotched((int)QuestState.Unknown);
                long time = save.QuestTimes.TryGetValue(kv.Key, out long t) ? t : 0L;
                story.RestoreQuest(kv.Key, raw, time);

                if (!legacy) continue;
                if (QuestLog.IsBotched(raw)) global.Restore(kv.Key, (int)QuestState.Botched);
                else if (raw == (int)QuestState.Completed || raw == (int)QuestState.OtherCompleted)
                    global.Restore(kv.Key, (int)QuestState.Completed);
            }

            if (legacy) return;
            foreach (KeyValuePair<int, int> kv in save.QuestGlobal) global.Restore(kv.Key, kv.Value);
        }

        private static int[] ToArray(System.Collections.Generic.IEnumerable<int> src)
            => new System.Collections.Generic.List<int>(src).ToArray();

        private static long TimeAt(long[] times, int index)
            => times != null && index < times.Length ? times[index] : 0L;

        private static void CaptureMarks(System.Collections.Generic.IReadOnlyList<BlessCurseMark> marks,
            out int[] ids, out long[] times)
        {
            ids = new int[marks.Count];
            times = new long[marks.Count];
            for (int i = 0; i < marks.Count; i++)
            {
                ids[i] = marks[i].Id;
                times[i] = marks[i].Time;
            }
        }
    }
}
