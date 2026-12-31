using System;
using System.Collections.Generic;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Text;

namespace Arcanum.Runtime.World
{
    /// <summary>The words of the game: the message files of the install (<c>mes/*.mes</c>), numbered lines each. A file
    /// is read when it is first asked for and kept for the session, with the corrections of <see cref="RetailTextCorrections"/>
    /// on it, in the language of the game. A line that is not there is an empty text. Without an install (a test) nothing is there.</summary>
    public sealed class GameTexts
    {
        public const string SpellFile = "mes/spell.mes";              // the names of the spells, which their rules begin with
        public const string SkillFile = "mes/skill.mes";
        public const string SchematicFile = "mes/schematic_text.mes"; // the names that rules/schematic.mes points at

        private const int FirstOfTheModule = 30000; // the game's own lines have lower numbers

        private readonly DatVirtualFileSystem _vfs;
        private readonly TextLanguage _language;
        private readonly Dictionary<string, MesFile> _files = new Dictionary<string, MesFile>(StringComparer.OrdinalIgnoreCase);

        public GameTexts(DatVirtualFileSystem vfs, TextLanguage language = null)
        {
            _vfs = vfs;
            _language = language ?? new TextLanguage();
            Generated = new GeneratedDialog(name => File(GeneratedDialog.TablePath(name)));
        }

        /// <summary>The interface: what the message window says of a level, a price, a weapon.</summary>
        public string Interface(int line) => Line("mes/intgame.mes", line);

        /// <summary>The character sheet.</summary>
        public string Sheet(int line) => Line("mes/charedit.mes", line);

        /// <summary>The inventory window.</summary>
        public string Inventory(int line) => Line("mes/inven_ui.mes", line);

        /// <summary>Resting and waiting.</summary>
        public string Sleep(int line) => Line("mes/sleepui.mes", line);

        /// <summary>The main menu, and what a save says of itself.</summary>
        public string Menu(int line) => Line("mes/mainmenu.mes", line);

        /// <summary>The names of the stats.</summary>
        public string Stat(int line) => Line("mes/stat.mes", line);

        /// <summary>The names of the skills (the basic ones from 0, the technological ones from 12) and what they are.</summary>
        public string Skill(int line) => Line(SkillFile, line);

        /// <summary>The skill bar.</summary>
        public string SkillBar(int line) => Line("mes/skill_ui.mes", line);

        /// <summary>The colleges, the spells and why one fails.</summary>
        public string Spell(int line) => Line(SpellFile, line);

        /// <summary>The technological disciplines and their degrees.</summary>
        public string Tech(int line) => Line("mes/tech.mes", line);

        /// <summary>What follows from a new level of a companion.</summary>
        public string Level(int line) => Line("mes/level.mes", line);

        /// <summary>What a creature carries and suffers.</summary>
        public string Critter(int line) => Line("mes/critter.mes", line);

        /// <summary>Why a thing cannot be taken, worn or used, and the kinds of ammunition.</summary>
        public string Item(int line) => Line("mes/item.mes", line);

        /// <summary>What a thing does, as its examination says (<c>item_effect_get</c>, 0x4D4080): the game's own things
        /// below 30000, the module's from there on.</summary>
        public string ItemEffects(int line)
            => Line(line < FirstOfTheModule ? "mes/item_effect.mes" : "mes/gameitemeffect.mes", line);

        /// <summary>Traps.</summary>
        public string Trap(int line) => Line("mes/trap.mes", line);

        /// <summary>The fight.</summary>
        public string Combat(int line) => Line("mes/combat.mes", line);

        /// <summary>The fate points and what they are spent on.</summary>
        public string Fate(int line) => Line("mes/fate_ui.mes", line);

        /// <summary>What a key opens.</summary>
        public string Key(int keyId) => Line("mes/gamekey.mes", keyId);

        /// <summary>The names and descriptions of the things that can be made, and the lines of the book.</summary>
        public string Schematic(int line) => Line(SchematicFile, line);

        /// <summary>The name or description of an object by its number: the game's own below 30000, the module's from there
        /// on. Null when it has none.</summary>
        public string Description(int id)
            => File(id < FirstOfTheModule ? "mes/description.mes" : "mes/gamedesc.mes")?.Get(id);

        /// <summary>The headline of a newspaper.</summary>
        public string Headline(int newspaper) => WrittenText.Headline(File("mes/gamenewspaper.mes"), newspaper);

        /// <summary>The lines that everybody says when his own dialog has none (<c>mes/gd_*.mes</c>).</summary>
        public GeneratedDialog Generated { get; internal set; }

        /// <summary>A text of our own, which no file of the install has, by its English words, with values in the places
        /// <c>%1</c>, <c>%2</c>.</summary>
        public string Own(string english, params object[] values) => _language.Own(english, values);

        /// <summary>How somebody thinks of the player (<c>mes/reaction.mes</c>), 0 the best.</summary>
        public string Reaction(int line) => Line("mes/reaction.mes", line);

        /// <summary>A line of a file; empty when the file or the line is not there.</summary>
        public string Line(string path, int line)
        {
            MesFile file = File(path);
            return file != null && file.TryGet(line, out string text) ? text : "";
        }

        /// <summary>A file, kept from now on. Null when the install has none of this name.</summary>
        public MesFile File(string path)
        {
            if (_files.TryGetValue(path, out MesFile file)) return file;
            return _files[path] = Read(path);
        }

        /// <summary>A file that is wanted once, to make a table of it.</summary>
        public MesFile Read(string path)
            => _vfs != null && _vfs.Exists(path)
                ? RetailTextCorrections.Apply(path, _language.Apply(path, MesReader.Read(_vfs.ReadText(path))), IsPrototypeOfMod) : null;

        private Dictionary<int, string> _prototypes;

        private bool IsPrototypeOfMod(int number)
        {
            _prototypes ??= ProtoLibrary.FilesOf(_vfs);
            return _prototypes.TryGetValue(number, out string file) && _vfs.OwnerOf(file) != null;
        }

        /// <summary>A dialog by its number; null when there is none.</summary>
        public DialogScript Dialog(int number) => DialogLocator.Load(_vfs, number, _language);
    }
}
