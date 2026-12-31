using System;
using System.Collections.Generic;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Quest;
using Arcanum.Formats.Text;
using Arcanum.Formats.Tiles;
using Arcanum.Formats.World;
using Arcanum.Magick;
using Arcanum.Runtime.Character;

namespace Arcanum.Runtime.World
{
    /// <summary>The tables of the game: levels, effects, spells, maps, quests and the rest, as the files of the install
    /// give them. They never change. What every session needs is read by <see cref="Read"/>, behind the loading screen; the
    /// others when they are first asked for. What the install does not have is null.</summary>
    public sealed class GameTables
    {
        private const int LearnableCount = 80;    // those of the sixteen colleges; behind them come the spells of things
        private const int StartingYearLine = 4;    // rules/gameinit.mes (gameinit.c:11)
        private const int StartingHourLine = 5;
        private const int EffectCount = 400;       // effect.c: the numbers there are
        private const string ObjectPatchPath = "rules/map.patch";
        private const string EyeCandyNames = "art/eye_candy/eye_candy.mes";

        private readonly DatVirtualFileSystem _vfs;
        private readonly GameTexts _texts;
        private Lazy<SchematicTable> _schematics;
        private readonly Lazy<InvenSourceTable> _stock;
        private readonly Lazy<AutoLevelSchemes> _autoLevel;
        private readonly Lazy<TileNameTable> _tileNames;
        private readonly Lazy<SpellEyeCandyResolver> _spellVisuals, _scriptVisuals, _trapVisuals, _weaponVisuals, _bloodVisuals;
        private readonly Lazy<ObjectPatch> _objectPatch;
        private readonly Lazy<AreaList> _areas;
        private MesFile _effects;
        private List<Spell> _spells, _learnable;

        public GameTables(DatVirtualFileSystem vfs, GameTexts texts)
        {
            _vfs = vfs;
            _texts = texts;
            _schematics = new Lazy<SchematicTable>(() => _vfs == null ? null
                : SchematicTable.Read(_texts.Read("rules/schematic.mes"), _texts.File(GameTexts.SchematicFile)));
            _stock = new Lazy<InvenSourceTable>(ReadStock);
            _autoLevel = new Lazy<AutoLevelSchemes>(() => _vfs == null ? null
                : new AutoLevelSchemes(_texts.Read("rules/gamelevel.mes"), _texts.Read("rules/userlevel.mes"),
                    _texts.Read("mes/gamelevelname.mes"), _texts.Read("mes/userlevelname.mes")));
            _tileNames = new Lazy<TileNameTable>(() =>
                _texts.Read("art/tile/tilename.mes") is MesFile names ? TileNameTable.FromMes(names) : null);
            _objectPatch = new Lazy<ObjectPatch>(() =>
                _vfs != null && _vfs.Exists(ObjectPatchPath) ? ObjectPatch.Read(_vfs.ReadAllBytes(ObjectPatchPath)) : null);
            _areas = new Lazy<AreaList>(() => _texts.Read("mes/gamearea.mes") is MesFile areas ? AreaList.FromMes(areas) : null);
            _spellVisuals = Visuals("rules/spelleyecandy.mes");
            _scriptVisuals = Visuals("rules/scripteyecandy.mes");
            _trapVisuals = Visuals("rules/trapeyecandy.mes");
            _weaponVisuals = Visuals("rules/weaponeyecandy.mes");
            _bloodVisuals = Visuals("rules/animeyecandy.mes");
        }

        /// <summary>The experience a level takes, and what a level brings.</summary>
        public LevelTable Levels { get; private set; }

        /// <summary>What a race changes in a character.</summary>
        public RaceStatsResolver Races { get; private set; }

        /// <summary>The backgrounds a character may have.</summary>
        public BackgroundLibrary Backgrounds { get; private set; }

        /// <summary>The blessings and the curses: their lines of the logbook and the effect each one has.</summary>
        public BlessCurseTable Blessings { get; private set; }

        public BlessCurseTable Curses { get; private set; }

        /// <summary>The maps by number and name.</summary>
        public MapList Maps { get; private set; }

        /// <summary>The quests: their lines of the logbook, their experience, the experience a script hands out.</summary>
        public QuestLog Quests { get; private set; }

        /// <summary>The places nobody teleports from or to.</summary>
        public AntiTeleportRules AntiTeleport { get; private set; }

        /// <summary>When creatures flee, fight and refuse, by the packet of each.</summary>
        internal AiParamsTable AiPackets { get; set; }

        /// <summary>All spells, those of things included.</summary>
        public IReadOnlyList<Spell> Spells => _spells;

        /// <summary>The eighty spells that can be learned.</summary>
        public IReadOnlyList<Spell> LearnableSpells => _learnable;

        /// <summary>What can be made, of what and by whom.</summary>
        public SchematicTable Schematics => _schematics.Value;

        /// <summary>What containers and merchants are filled with, and what they buy.</summary>
        public InvenSourceTable Stock => _stock.Value;

        /// <summary>The schemes that spend the points of a new level by themselves.</summary>
        public AutoLevelSchemes AutoLevel => _autoLevel.Value;

        /// <summary>The kinds of ground: what can be walked, how it sounds.</summary>
        public TileNameTable TileNames => _tileNames.Value;

        /// <summary>The places of the world map: name, description, where each lies.</summary>
        public AreaList Areas => _areas.Value;

        /// <summary>The module's corrections of single objects.</summary>
        public ObjectPatch ObjectPatch => _objectPatch.Value;

        /// <summary>The visual effects: of the spells by number and stage, of scripts and traps, of a blow with a weapon, of
        /// the blood it draws.</summary>
        public SpellEyeCandyResolver SpellVisuals => _spellVisuals.Value;

        public SpellEyeCandyResolver ScriptVisuals => _scriptVisuals.Value;
        public SpellEyeCandyResolver TrapVisuals => _trapVisuals.Value;
        public SpellEyeCandyResolver WeaponVisuals => _weaponVisuals.Value;
        public SpellEyeCandyResolver BloodVisuals => _bloodVisuals.Value;

        /// <summary>The hour of day a new game begins at (<c>gameinit_mod_load</c>, gameinit.c:89-117): 15 in Arcanum. The
        /// engine falls back to 15 without the file, and to its built-in 10 without the entry.</summary>
        public int StartHour { get; private set; } = 15;

        /// <summary>The year a new game begins in.</summary>
        public int StartYear { get; private set; } = GameCalendar.UsualStartYear;

        /// <summary>Reads what every session needs.</summary>
        public void Read()
        {
            if (_texts.Read("rules/xp_level.mes") is MesFile levels) Levels = new LevelTable(levels);
            if (_texts.Read("rules/MapList.mes") is MesFile maps) Maps = MapList.Read(maps);
            ReadQuests();

            _effects = WithModuleRows(_texts.Read("rules/effect.mes"), "rules/gameeffect.mes", 0, 49); // 0x4E9B40
            if (_effects != null) Races = new RaceStatsResolver(_effects);
            if (_texts.Read("rules/backgrnd.mes") is MesFile backgrounds) Backgrounds = new BackgroundLibrary(backgrounds, _texts.Read("mes/gameback.mes"));
            Blessings = BlessCurseTable.Read(_texts.Read("mes/gamebless.mes"));
            Curses = BlessCurseTable.Read(_texts.Read("mes/gamecurse.mes"));

            if (WithModuleRows(_texts.Read("rules/ai_params.mes"), "rules/gameai.mes", 100, 149) is MesFile ai) AiPackets = AiParamsTable.Read(ai); // 0x4A8400
            ReputationRules.Table = ReputationTable.Read(_texts.Read("rules/gamerep.mes") ?? new MesFile(new List<KeyValuePair<int, string>>())); // a module may have none
            ReputationRules.Names = _texts.Read("mes/gamereplog.mes");
            AntiTeleport = new AntiTeleportRules(_texts.Read("rules/antiteleport.mes"));
            ReadSpells();
            ReadStart();
        }

        // Some tables of the engine keep a range of numbers for the module, which has a file of its own for it.
        private MesFile WithModuleRows(MesFile table, string path, int first, int last)
            => table?.MergedWith(_texts.Read(path)?.Within(first, last));

        /// <summary>The blessings or the curses.</summary>
        public BlessCurseTable Marks(bool isBlessing) => isBlessing ? Blessings : Curses;

        /// <summary>A spell by its number. Null when there is none.</summary>
        public Spell FindSpell(int id)
        {
            if (_spells == null) return null;
            foreach (Spell spell in _spells)
                if (spell != null && spell.Id == id) return spell;
            return null;
        }

        /// <summary>The row of a creature's packet, or the engine's own without the table.</summary>
        public AiParams AiRow(int packet) => AiPackets != null ? AiPackets.For(packet) : AiParamsTable.DefaultRow;

        /// <summary>The changes that a numbered effect makes. Null when it makes none, or is none.</summary>
        public Effect BuildEffect(int number, string name, EffectCause cause, float duration = 0f)
            => RaceStatsResolver.BuildEffect(_effects, number, name, cause, duration);

        /// <summary>What a blessing or a curse changes. Null when it changes nothing.</summary>
        public Effect BuildMarkEffect(int number, bool isBlessing)
        {
            BlessCurseEntry entry = Marks(isBlessing)?.Get(number);
            if (entry == null || entry.EffectNum <= 0) return null;
            Effect effect = BuildEffect(entry.EffectNum, isBlessing ? $"Blessing {entry.Id}" : $"Curse {entry.Id}",
                isBlessing ? EffectCause.Bless : EffectCause.Curse);
            if (effect != null) effect.Source = entry;
            return effect;
        }

        /// <summary>There is an effect of this number, whether or not it changes anything (<c>effect_add</c>, 0x4E9F70).</summary>
        public bool HasEffect(int number) => _effects != null && number >= 0 && number < EffectCount;

        /// <summary>The name of a schematic as the engine's <c>schematic_ui_product_name</c> gives it (0x56E9D0): the name
        /// line of its record, and not the name of the thing it makes, which differs for 12 of the 62 found ones
        /// ("Illuminated Decoy", "Bullets", …). A number without a record reads line 0 of the texts, as <c>atoi</c> of a
        /// missing line does.</summary>
        public string SchematicName(int schematic)
            => Schematics?.Get(schematic) is SchematicInfo info ? info.Name ?? "" : _texts.Schematic(0);

        // quest.c: the experience table is the engine's own (quest_init). The quests are the module's and may be missing, and
        // the texts of the logbook are read only when they are there (quest_mod_load).
        private void ReadQuests()
        {
            MesFile quests = _texts.Read("rules/gamequest.mes");
            Quests = QuestLog.FromMes(quests != null ? _texts.Read("mes/gamequestlog.mes") : null, _texts.Read("rules/xp_quest.mes"),
                quests, quests != null ? _texts.Read("mes/gamequestlogdumb.mes") : null);
        }

        // Every spell with its visual effects, all six stages of them. A stage whose picture this install lacks has none.
        private void ReadSpells()
        {
            MesFile names = _texts.File(GameTexts.SpellFile), list = _texts.Read("rules/spelllist.mes");
            if (names == null || list == null) return;
            List<Spell> spells = new SpellRulesResolver(names, list, _texts.Read("rules/magictech.mes")).BuildCatalog();
            if (SpellVisuals != null)
                foreach (Spell spell in spells) SpellVisuals.ResolveInto(spell);
            PutSpells(spells);
        }

        private InvenSourceTable ReadStock()
        {
            if (!(_texts.Read("rules/invensource.mes") is MesFile sources)) return null;
            InvenSourceTable stock = InvenSourceTable.Read(sources);
            if (_texts.Read("rules/invensourcebuy.mes") is MesFile buys) stock.ReadBuyLists(buys); // optional: invensource.c:107
            return stock;
        }

        private void ReadStart()
        {
            if (!(_texts.Read("rules/gameinit.mes") is MesFile init)) return;
            if (int.TryParse(init.Get(StartingYearLine)?.Trim(), out int year) && year >= 0) StartYear = year; // gameinit.c:109
            StartHour = int.TryParse(init.Get(StartingHourLine)?.Trim(), out int hour) && hour >= 0 && hour < 24 ? hour : 10;
        }

        private Lazy<SpellEyeCandyResolver> Visuals(string path) => new Lazy<SpellEyeCandyResolver>(() =>
            _texts.Read(path) is MesFile rows && _texts.File(EyeCandyNames) is MesFile names ? new SpellEyeCandyResolver(null, rows, names) : null);

        internal void PutSpells(List<Spell> spells)
        {
            _spells = spells;
            _learnable = spells.FindAll(spell => spell.Id >= 0 && spell.Id < LearnableCount);
        }

        internal void PutSchematics(SchematicTable schematics) => _schematics = new Lazy<SchematicTable>(() => schematics);
    }
}
