using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.UI
{
    /// <summary>What the message window is given to say (engine <c>ui_display_msg</c>, game/ui.c, to
    /// <c>intgame_message_window_display_msg</c>, ui/intgame.c): sends the messages, and puts those of a spell, a level or a
    /// schematic into the words of the game. The window, its history and which hint waits are the interface's
    /// (<see cref="InterfaceHud"/>, <see cref="HudMessageLog"/>). Without an interface nothing is said. Lives as long as a
    /// session.</summary>
    public sealed class HudMessages
    {
        // mes/intgame.mes.
        private const int NowLevelLine = 11, PointsToSpendLine = 12, PoisonAbsorbedLine = 13, MinimumIntelligenceLine = 17,
            LevelUpLine = 21, MinimumStatLine = 28, FatigueCostLine = 59, MinimumWillpowerLine = 73, SecondLine = 74, SecondsLine = 75;

        // mes/tech.mes: the names of the disciplines at 0-7, of the degrees at 8-15, the descriptions of the disciplines at
        // 16-23, of the degrees at 24 + 8 · discipline + degree (tech.c:117-180).
        private const int DegreeNameLine = 8, DisciplineDescriptionLine = 16, DegreeDescriptionLine = 24;
        private const int AlreadyKnownSchematicLine = 88, LearnedSchematicLine = 89;

        // mes/spell.mes.
        private const int CollegeNameLine = 500, SpellDescriptionLine = 700, CollegeDescriptionLine = 8000, MasterDescriptionLine = 9000;

        private const int CollegeArt = 446; // the pictures of the sixteen colleges, one after the other

        private readonly InterfaceHud _hud;
        private readonly GameTexts _texts;
        private readonly GameTables _tables;
        private readonly ProtoLibrary _protos;
        private readonly LocalPlayer _player;

        /// <param name="hud">None in a scene without an interface.</param>
        public HudMessages(InterfaceHud hud, GameTexts texts, GameTables tables, ProtoLibrary protos, LocalPlayer player)
        {
            _hud = hud;
            _texts = texts;
            _tables = tables;
            _protos = protos;
            _player = player;
        }

        /// <summary>Sends a message to the window (engine <c>ui_display_msg</c>). False when it was not drawn: no interface,
        /// or a hint held back.</summary>
        public bool Show(HudMessage message) => _hud && _hud.ShowMessage(message);

        /// <summary>A plain message of a kind: an exclamation, which is kept and has its sound, or feedback, a hint that is
        /// drawn and forgotten.</summary>
        public bool Show(UiMessageKind kind, string text) => !string.IsNullOrEmpty(text) && Show(HudMessage.Plain(kind, text));

        /// <summary>A hint.</summary>
        public bool Hint(string text) => Show(UiMessageKind.Feedback, text);

        /// <summary>An exclamation (engine <c>ui_display_warning</c>, tb_ui.c <c>display_warning</c>, 0x57CBE0).</summary>
        public bool Warn(string text) => Show(UiMessageKind.Exclamation, text);

        /// <summary>A plain centred string that is not remembered (engine <c>intgame_message_window_display_str</c>).</summary>
        public bool ShowText(string text) => _hud && _hud.ShowText(text);

        /// <summary>The description of an item in the place of the window (engine <c>intgame_examine_item</c>). Null wipes
        /// the window.</summary>
        public void ShowRollover(HudMessage item)
        {
            if (_hud) _hud.SetRollover(item);
        }

        /// <summary>Wipes the window (engine <c>intgame_message_window_clear</c>).</summary>
        public void Clear()
        {
            if (_hud) _hud.ClearMessage();
        }

        /// <summary>A line of the character sheet (<c>mes/charedit.mes</c>): 109 to 116 are those of the stats.</summary>
        public HudMessage SheetHint(int line)
            => HudMessage.Plain(line >= 109 && line <= 116 ? UiMessageKind.Stat : UiMessageKind.Feedback, _texts.Sheet(line));

        /// <summary>A skill, the basic ones from 0 and the technological ones behind them: its name, what it is, and the stat
        /// that its next point takes.</summary>
        public HudMessage SkillHint(Critter subject, int index)
        {
            bool isBasic = index < CritterSkills.BasicCount;
            var skill = (BasicSkill)index;
            var tech = (TechSkill)(index - CritterSkills.BasicCount);
            int next = 4 * (1 + (isBasic ? subject.Skills.Basic(skill) : subject.Skills.Tech(tech)));
            Stat stat = isBasic ? Advancement.GoverningStat(skill) : Advancement.GoverningStat(tech);
            HudMessage message = HudMessage.Titled(UiMessageKind.Skill, _texts.Skill(index), _texts.Skill(20 + index));
            for (int level = 1; level <= 20; level++)
            {
                if (Advancement.MaxSkillLevelForStat(level) < next) continue;
                message.HeaderRight = $"{_texts.Interface(MinimumStatLine + (int)stat)}: {level}";
                break;
            }

            return message;
        }

        /// <summary>The spells page of the sheet: why a spell cannot be bought. <c>spell_ui_add</c> asks for character points
        /// before level, intelligence and willpower.</summary>
        public void WarnOfSpellPrice(Critter pc, int row)
        {
            int line = pc.UnspentPoints < 1 ? 18 : pc.Level < Advancement.SpellMinLevel[row] ? 30
                : pc.Stats.Effective(Stat.Intelligence) < 5 ? 26 : 36;
            Warn(_texts.Sheet(line));
        }

        /// <summary>The name of a college.</summary>
        public string CollegeName(int college) => _texts.Spell(CollegeNameLine + college);

        /// <summary>The pointer is over a college: its name over its description, that of a master to its master.</summary>
        public void HoverCollege(int college, bool isOver)
        {
            if (!isOver)
            {
                Clear();
                return;
            }

            WorldObject body = _player.Character?.Body;
            int description = body && body.SpellMastery == college ? MasterDescriptionLine : CollegeDescriptionLine;
            Show(HudMessage.Titled(UiMessageKind.College, CollegeName(college), _texts.Spell(description + college), CollegeArt + college));
        }

        /// <summary>The pointer is over a spell: its name, the willpower it takes, what it costs the player and what it is.</summary>
        public void HoverSpell(Spell spell, bool isOver)
        {
            if (!isOver || spell == null)
            {
                Clear();
                return;
            }

            Critter pc = _player.Character;
            bool isDwarf = pc?.Race == Race.Dwarf;
            bool isMaster = pc != null && Casting.Mastered(pc, spell);
            int seconds = (int)SpellRules.MaintainIntervalSeconds(spell, isMaster);
            string price = $"{_texts.Interface(FatigueCostLine)}: {SpellRules.CastCost(spell, isDwarf, isMaster)}";
            if (seconds > 0)
            {
                string period = seconds == 1 ? _texts.Interface(SecondLine) : $"{seconds} {_texts.Interface(SecondsLine)}";
                price += $"  ({SpellRules.MaintainCost(spell, isDwarf)} / {period})";
            }

            HudMessage hint = HudMessage.Titled(UiMessageKind.Spell, spell.Name,
                _texts.Spell(SpellDescriptionLine + spell.Id), CollegeArt + (int)spell.College);
            hint.Second = $"{_texts.Interface(MinimumWillpowerLine)}: {spell.MinWillpower}";
            hint.SecondRight = price;
            hint.BodyPlace = HudMessageBody.UnderSecondLine;
            Show(hint);
        }

        /// <summary>A discipline: its name over its description (engine <c>UI_MSG_TYPE_TECH</c>, intgame.c:5802-5814). The
        /// rollover of a tab of the schematic book and of the character sheet.</summary>
        public HudMessage Discipline(int tech)
            => HudMessage.Titled(UiMessageKind.Tech, _texts.Tech(tech), _texts.Tech(DisciplineDescriptionLine + tech));

        /// <summary>A degree (engine <c>UI_MSG_TYPE_DEGREE</c>, intgame.c:5815-5838): its name, "Minimum IN: n" at the right,
        /// and what it teaches in this discipline.</summary>
        public HudMessage Degree(int tech, int degree)
        {
            HudMessage message = HudMessage.Titled(UiMessageKind.Degree, DegreeName(degree), _texts.Tech(DegreeDescriptionLine + 8 * tech + degree));
            message.HeaderRight = $"{_texts.Interface(MinimumIntelligenceLine)}: {Advancement.TechDegreeMinIntelligence[degree]}";
            return message;
        }

        /// <summary>The name of a degree of a discipline.</summary>
        public string DegreeName(int degree) => _texts.Tech(DegreeNameLine + degree);

        /// <summary>What a degree teaches to make, and of what: two lines.</summary>
        public string DegreeSchematic(int tech, int degree)
        {
            SchematicInfo schematic = _tables.Schematics?.Get(SchematicTable.LearnedSchematic(tech, degree));
            if (schematic == null) return "";
            string Component(int[] choices)
                => choices.Length > 0 && _protos.Get(choices[0])?.Description is int name ? _texts.Description(name) : "";
            return $"{schematic.Name}\n[{Component(schematic.Item1)}]+[{Component(schematic.Item2)}]";
        }

        /// <summary>The receipt of a schematic paper (engine <c>tech_learn_schematic</c>, tech.c:392-408, to
        /// <c>UI_MSG_TYPE_SCHEMATIC</c>, intgame.c:5872-5884): the schematic's own name over "You have learned a new
        /// schematic!" or "You already know this schematic.". It stays and goes into the history.</summary>
        public HudMessage Schematic(int schematic, bool isKnown)
            => HudMessage.Titled(UiMessageKind.Schematic, _tables.SchematicName(schematic),
                _texts.Tech(isKnown ? AlreadyKnownSchematicLine : LearnedSchematicLine));

        /// <summary>A new level (engine <c>level_recalc</c>, level.c:486-529, to <c>UI_MSG_TYPE_LEVEL</c>,
        /// intgame.c:5534-5571): "Level Up", the level, and the character points there are to spend.</summary>
        public HudMessage Level(int level, int unspentPoints)
        {
            return new HudMessage
            {
                Kind = UiMessageKind.Level,
                Text = Format(NowLevelLine, level),
                Header = _texts.Interface(LevelUpLine),
                Second = Format(NowLevelLine, level),
                Third = Format(PointsToSpendLine, unspentPoints),
            };
        }

        /// <summary>A blessing or a curse received (bless.c:173-181, curse.c:172-180, to intgame.c:5593-5630): the file's line
        /// 1000 over the description of the mark, which is not cut.</summary>
        public HudMessage Mark(int id, bool isBlessing)
        {
            BlessCurseTable table = _tables.Marks(isBlessing);
            HudMessage message = HudMessage.Titled(isBlessing ? UiMessageKind.Bless : UiMessageKind.Curse,
                table?.GenericMessage ?? "", table?.Get(id)?.ActivateMessage ?? "");
            message.Text = message.Header;
            return message;
        }

        /// <summary>The printed line of a script (<c>script_print_line</c>, script.c:2936-2990): a line of its dialog file,
        /// sent as the kind the action names, with both numbers zero. 186 of the 189 shipped actions name feedback (6), a hint
        /// that is wiped when the pointer leaves what was examined. Two name another kind by what looks like a slip and so
        /// wear its layout in retail: script 1021 prints as a level-up (0), the Pillar of Truth's examine script 1143 as a
        /// poisoning (1).</summary>
        public HudMessage Printed(int number, string text)
        {
            // A number that is no kind is stored by the engine and draws nothing (the switch of 0x5529C0 has no default).
            // Here it is shown as feedback rather than lost.
            UiMessageKind kind = number >= 0 && number <= (int)UiMessageKind.Schematic ? (UiMessageKind)number : UiMessageKind.Feedback;
            switch (kind)
            {
                case UiMessageKind.Level:
                    // The header and "…level 0", then the text where the engine writes the string of an auto-levelled
                    // character. Which of its two branches retail takes is not knowable: the number that decides is never set
                    // by script_print_line.
                    return new HudMessage
                    {
                        Kind = kind,
                        Text = text,
                        Header = _texts.Interface(LevelUpLine),
                        Second = Format(NowLevelLine, 0),
                        Body = text,
                        BodyPlace = HudMessageBody.UnderSecondLine,
                    };
                case UiMessageKind.Poison:
                    return new HudMessage
                    {
                        Kind = kind,
                        Text = text,
                        Header = text,
                        Second = Format(PoisonAbsorbedLine, 0),
                        IsSecondRed = true,
                    };
                case UiMessageKind.Curse:
                case UiMessageKind.Bless:
                    HudMessage mark = HudMessage.Titled(kind, text, ""); // the description of mark 0 is empty
                    mark.Text = text;
                    return mark;
                case UiMessageKind.Schematic:
                    return HudMessage.Titled(kind, _tables.SchematicName(0), text);
                case UiMessageKind.Exclamation:
                case UiMessageKind.Question:
                case UiMessageKind.Stat:
                    return HudMessage.Plain(kind, text);
                default: // feedback. A skill, spell, college, discipline or degree number 0 is not printed.
                    return HudMessage.Plain(UiMessageKind.Feedback, text);
            }
        }

        // The engine's "%d" in a line of a message file.
        private string Format(int line, int value) => _texts.Interface(line).Replace("%d", value.ToString());
    }
}
