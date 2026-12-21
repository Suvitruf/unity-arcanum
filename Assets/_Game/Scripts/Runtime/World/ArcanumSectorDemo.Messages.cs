using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.UI;

namespace Arcanum.Runtime.World
{
    // The world's side of the interface's message window (engine game/ui.c ui_display_msg →
    // ui/intgame.c intgame_message_window_display_msg): the messages the game sends, put into words
    // from the tables the world holds. The window, its history and the hint rule are the HUD's
    // (UI.InterfaceHud, UI.HudMessageLog).
    public sealed partial class ArcanumSectorDemo
    {
        private MesFile _characterEditMes;
        private static readonly int[] AlignmentArts = { 634, 390, 389, 388, 387, 386 };

        internal int RemainingExperience(Critter subject)
            => _levelTable?.Remaining(subject.Level, StatLevel(subject.Body, 18)) ?? 0;

        internal string SheetLine(int line) => MesLine(ref _characterEditMes, "mes/charedit.mes", line);
        internal string SkillLine(int line) => MesLine(ref _skillNames, "mes/skill.mes", line);
        internal string StatLine(int line) => MesLine(ref _statNames, "mes/stat.mes", line);

        internal HudMessage SheetHint(int line)
            => HudMessage.Plain(line >= 109 && line <= 116 ? UiMessageKind.Stat : UiMessageKind.Feedback, SheetLine(line));

        internal HudMessage SkillHint(Critter subject, int index)
        {
            bool basic = index < CritterSkills.BasicCount;
            var skill = (BasicSkill)index;
            var tech = (TechSkill)(index - CritterSkills.BasicCount);
            int next = 4 * (1 + (basic ? subject.Skills.Basic(skill) : subject.Skills.Tech(tech)));
            Stat stat = basic ? Advancement.GoverningStat(skill) : Advancement.GoverningStat(tech);
            var message = HudMessage.Titled(UiMessageKind.Skill, SkillLine(index), SkillLine(20 + index));
            for (int level = 1; level <= 20; level++)
            {
                if (Advancement.MaxSkillLevelForStat(level) < next) continue;
                message.HeaderRight = $"{InterfaceLine(28 + (int)stat)}: {level}";
                break;
            }
            return message;
        }

        internal string DegreeLines(int tech, int degree)
        {
            SchematicInfo schematic = Schematics?.Get(SchematicTable.LearnedSchematic(tech, degree));
            if (schematic == null) return "";
            string Component(int[] choices) => choices.Length == 0 ? "" : ProtoDisplayName(choices[0]);
            return $"{schematic.Name}\n[{Component(schematic.Item1)}]+[{Component(schematic.Item2)}]";
        }

        public string SpellMinimumLine(int row) =>
            $"{MesLine(ref _characterEditMes, "mes/charedit.mes", 44)}: {Advancement.SpellMinLevel[row]}";

        public void SpellPurchaseError(Critter pc, int row)
        {
            // spell_ui_add checks character points before level, intelligence and willpower.
            int line = pc.UnspentPoints < 1 ? 18 : pc.Level < Advancement.SpellMinLevel[row] ? 30
                : pc.Stats.Effective(Stat.Intelligence) < 5 ? 26 : 36;
            ShowHudWarning(MesLine(ref _characterEditMes, "mes/charedit.mes", line));
        }

        public string CollegeName(int college) => MesLine(ref _spellMes, "mes/spell.mes", 500 + college);

        public void HoverCollege(int college, bool show)
        {
            if (!show) { ClearHudMessage(); return; }
            int key = _playerObject && _playerObject.SpellMastery == college ? 9000 : 8000;
            ShowHudMessage(HudMessage.Titled(UiMessageKind.College, CollegeName(college),
                MesLine(ref _spellMes, "mes/spell.mes", key + college), 446 + college));
        }

        public void HoverSpell(Spell spell, bool show)
        {
            if (!show || spell == null) { ClearHudMessage(); return; }
            Critter pc = LocalCritter;
            bool dwarf = pc?.Race == Race.Dwarf;
            bool master = pc != null && Casting.Mastered(pc, spell);
            int seconds = (int)SpellRules.MaintainIntervalSeconds(spell, master);
            string price = $"{InterfaceLine(59)}: {SpellRules.CastCost(spell, dwarf, master)}";
            if (seconds > 0)
            {
                string period = seconds == 1 ? InterfaceLine(74) : $"{seconds} {InterfaceLine(75)}";
                price += $"  ({SpellRules.MaintainCost(spell, dwarf)} / {period})";
            }

            HudMessage hint = HudMessage.Titled(UiMessageKind.Spell, spell.Name,
                MesLine(ref _spellMes, "mes/spell.mes", 700 + spell.Id), 446 + (int)spell.College);
            hint.Second = $"{InterfaceLine(73)}: {spell.MinWillpower}";
            hint.SecondRight = price;
            hint.BodyPlace = HudMessageBody.UnderSecondLine;
            ShowHudMessage(hint);
        }

        public int AlignmentArt(WorldObject obj)
        {
            if (!obj || !_playerObject || (_playerObject.SpellFlags & 0x80) == 0
                || (obj.Type != ObjectType.Pc && obj.Type != ObjectType.Npc)
                || (obj != _playerObject && CombatEngaged && !obj.IsDead)) return 0;
            return AlignmentArts[System.Math.Clamp((GetStat(obj, 19) + 1000) / (2000 / 6), 0, 5)];
        }

        public void HighlightMaintained(MaintainedSpell run)
        {
            if (!_hoverCtrl) return;
            WorldObject target = run?.TargetObject;
            if (!target && run != null) target = run.SummonedObjects.Find(obj => obj);
            _hoverCtrl.SpellHighlight = target ? target : run?.Parent;
        }

        private InterfaceHud Hud
        {
            get
            {
                if (!_hud) _hud = FindFirstObjectByType<InterfaceHud>();
                return _hud;
            }
        }

        /// <summary>Sends a message to the message window (engine <c>ui_display_msg</c>); false when it
        /// was not drawn — no interface, or a hint held back.</summary>
        public bool ShowHudMessage(HudMessage message)
        {
            InterfaceHud hud = Hud;
            return hud && hud.ShowMessage(message);
        }

        /// <summary>A plain message of a kind — an exclamation (kept, with its sound) or feedback (a
        /// hint, drawn and forgotten).</summary>
        public bool ShowHudMessage(UiMessageKind kind, string text)
            => !string.IsNullOrEmpty(text) && ShowHudMessage(HudMessage.Plain(kind, text));

        /// <summary>Engine <c>ui_display_warning</c> (tb_ui.c <c>display_warning</c>, 0x57CBE0): an
        /// exclamation.</summary>
        public bool ShowHudWarning(string text) => ShowHudMessage(UiMessageKind.Exclamation, text);

        /// <summary>A plain centred string, not remembered (engine
        /// <c>intgame_message_window_display_str</c>).</summary>
        public bool ShowHudText(string text)
        {
            InterfaceHud hud = Hud;
            return hud && hud.ShowText(text);
        }

        /// <summary>The description of a thing in the message window's place (engine
        /// <c>intgame_examine_object</c>); null wipes the window.</summary>
        public void ShowHudRollover(string text)
        {
            InterfaceHud hud = Hud;
            if (hud) hud.SetRollover(text);
        }

        /// <summary>Wipes the message window (engine <c>intgame_message_window_clear</c>).</summary>
        public void ClearHudMessage()
        {
            if (_hud) _hud.ClearMessage();
        }

        /// <summary>A line of <c>mes/intgame.mes</c>.</summary>
        public string InterfaceLine(int line) => MesLine(ref _intgameMes, "mes/intgame.mes", line);

        /// <summary>Turn-based combat is on and the turn is not the local player's: the interface takes
        /// no key and no button (engine <c>intgame_process_event</c>, retail 0x54B647-0x54B69F).</summary>
        public bool IsOthersTurn => Combat != null && Combat.TurnBasedActive && !Combat.IsTurn(LocalCritter);

        // mes/tech.mes: the discipline names at 0-7, the degree names at 8-15, the discipline
        // descriptions at 16-23, the degree descriptions at 24 + 8·discipline + degree (tech.c:117-180).
        private const int TechNameLine = 0, DegreeNameLine = 8, TechDescriptionLine = 16, DegreeDescriptionLine = 24;

        /// <summary>A technological discipline's name (<c>tech_discipline_name_get</c>).</summary>
        public string TechDisciplineName(int tech) => _techMes?.Get(TechNameLine + tech) ?? "";

        /// <summary>The message of a discipline — its name over its description (engine
        /// <c>UI_MSG_TYPE_TECH</c>, intgame.c:5802-5814): the rollover of a tab of the schematic book
        /// and of the character sheet.</summary>
        public HudMessage TechMessage(int tech)
            => HudMessage.Titled(UiMessageKind.Tech, TechDisciplineName(tech), _techMes?.Get(TechDescriptionLine + tech) ?? "");

        /// <summary>The message of a degree (engine <c>UI_MSG_TYPE_DEGREE</c>, intgame.c:5815-5838):
        /// its name, "Minimum IN: n" at the right, and what it teaches in this discipline.</summary>
        public HudMessage DegreeMessage(int tech, int degree)
        {
            HudMessage message = HudMessage.Titled(UiMessageKind.Degree, _techMes?.Get(DegreeNameLine + degree) ?? "",
                _techMes?.Get(DegreeDescriptionLine + 8 * tech + degree) ?? "");
            message.HeaderRight = $"{InterfaceLine(MinimumIntelligenceLine)}: {Character.Advancement.TechDegreeMinIntelligence[degree]}";
            return message;
        }

        private const int MinimumIntelligenceLine = 17; // intgame.mes

        /// <summary>The receipt of a schematic paper (engine <c>tech_learn_schematic</c>, tech.c:392-408
        /// → <c>UI_MSG_TYPE_SCHEMATIC</c>, intgame.c:5872-5884): the schematic's own name
        /// (<c>schematic_ui_product_name</c>, 0x56E9D0 — the name line of its record, not the name of
        /// what it makes) over <c>tech.mes</c> 89 "You have learned a new schematic!" or 88 "You
        /// already know this schematic.". A kept message: it stays and goes into the history.</summary>
        public HudMessage SchematicMessage(int schematicId, bool isKnown)
        {
            string line = _techMes?.Get(isKnown ? AlreadyKnownSchematicLine : LearnedSchematicLine) ?? "";
            return HudMessage.Titled(UiMessageKind.Schematic, SchematicName(schematicId), line);
        }

        private const int AlreadyKnownSchematicLine = 88, LearnedSchematicLine = 89; // tech.mes

        /// <summary>The level-up message (engine <c>level_recalc</c>, level.c:486-529 →
        /// <c>UI_MSG_TYPE_LEVEL</c>, intgame.c:5534-5571): "Level Up", the new level, and the character
        /// points there are to spend.</summary>
        public HudMessage LevelMessage(int level, int unspentPoints)
        {
            return new HudMessage
            {
                Kind = UiMessageKind.Level,
                Text = FormatNumber(InterfaceLine(NowLevelLine), level),
                Header = InterfaceLine(LevelUpLine),
                Second = FormatNumber(InterfaceLine(NowLevelLine), level),
                Third = FormatNumber(InterfaceLine(PointsToSpendLine), unspentPoints),
                Body = null,
            };
        }

        private const int NowLevelLine = 11, PointsToSpendLine = 12, LevelUpLine = 21; // intgame.mes

        /// <summary>The message of a blessing or a curse received (bless.c:173-181, curse.c:172-180 →
        /// intgame.c:5593-5630): the file's line 1000 over the description of the mark.</summary>
        public HudMessage BlessCurseMessage(BlessCurseTable table, BlessCurseEntry entry, bool isBlessing)
        {
            // The engine's str is the header (the file's line 1000); the description is not cut.
            HudMessage message = HudMessage.Titled(isBlessing ? UiMessageKind.Bless : UiMessageKind.Curse,
                table?.GenericMessage ?? "", entry?.ActivateMessage ?? "");
            message.Text = message.Header;
            return message;
        }

        /// <summary>The message of a script's printed line (<c>script_print_line</c>, script.c:2936-2990):
        /// the line of the script's dialog file, sent as the kind the action names, with both numbers
        /// zero. 186 of the 189 shipped actions name feedback (6) — a hint, drawn and forgotten, wiped
        /// when the pointer leaves what was examined. Two name another kind by what looks like a slip
        /// and so wear its layout in retail: script 1021 prints as a level-up (0), the Pillar of
        /// Truth's examine script 1143 as a poisoning (1).</summary>
        public HudMessage PrintedMessage(int messageKind, string text)
        {
            // A number that is no kind is stored by the engine and draws nothing (the switch of
            // 0x5529C0 has no default); here it is shown as feedback rather than lost.
            UiMessageKind kind = messageKind >= 0 && messageKind <= (int)UiMessageKind.Schematic
                ? (UiMessageKind)messageKind : UiMessageKind.Feedback;
            switch (kind)
            {
                case UiMessageKind.Level:
                    // The header and "…level 0", then the text where the engine writes the string of an
                    // auto-levelled character; which of its two branches retail takes is not knowable —
                    // the number that decides is never set by script_print_line.
                    return new HudMessage
                    {
                        Kind = kind,
                        Text = text,
                        Header = InterfaceLine(LevelUpLine),
                        Second = FormatNumber(InterfaceLine(NowLevelLine), 0),
                        Body = text,
                        BodyPlace = HudMessageBody.UnderSecondLine,
                    };
                case UiMessageKind.Poison:
                    return new HudMessage
                    {
                        Kind = kind,
                        Text = text,
                        Header = text,
                        Second = FormatNumber(InterfaceLine(PoisonAbsorbedLine), 0),
                        IsSecondRed = true,
                    };
                case UiMessageKind.Curse:
                case UiMessageKind.Bless:
                {
                    HudMessage mark = HudMessage.Titled(kind, text, ""); // the description of mark 0 is empty
                    mark.Text = text;
                    return mark;
                }
                case UiMessageKind.Schematic:
                    return HudMessage.Titled(kind, SchematicName(0), text);
                case UiMessageKind.Exclamation:
                case UiMessageKind.Question:
                case UiMessageKind.Stat:
                    return HudMessage.Plain(kind, text);
                default: // feedback; a skill, spell, college, discipline or degree number 0 is not printed
                    return HudMessage.Plain(UiMessageKind.Feedback, text);
            }
        }

        private const int PoisonAbsorbedLine = 13; // intgame.mes

        // The engine's "%d" in a line of a message file.
        private static string FormatNumber(string format, int value)
            => string.IsNullOrEmpty(format) ? "" : format.Replace("%d", value.ToString());
    }
}
