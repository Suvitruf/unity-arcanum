using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Saves
{
    /// <summary>
    /// The names in a save are words of the language it was played in. When the game has another one now, every name that
    /// is a line of the game becomes the same line of the new language; what the player wrote stays.
    /// </summary>
    public sealed class SavedNames
    {
        // Where the name of a thing comes from: ObjectBuilder.NameOf and NameKey.
        private static readonly string[] Files = { "mes/description.mes", "mes/gamedesc.mes", "mes/gamekey.mes" };

        private readonly GameTexts _before, _now;
        private readonly ProtoLibrary _protos;
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>();

        /// <param name="before">The texts in the language of the save.</param>
        /// <param name="now">The texts in the language of the game.</param>
        public SavedNames(GameTexts before, GameTexts now, ProtoLibrary protos)
        {
            _before = before;
            _now = now;
            _protos = protos;
            foreach (string path in Files)
            {
                MesFile lines = _before.File(path);
                if (lines == null) continue;
                foreach (KeyValuePair<int, string> line in lines.Entries)
                    if (_now.File(path)?.Get(line.Key) is string name) _names.TryAdd(line.Value, name);
            }
        }

        public void Translate(CharacterSaveData data)
        {
            WorldSaveData world = data.World;
            Translate(world.PlayerItems);
            foreach (WorldItemRecord item in Every(world.WorldItems)) Translate(item.Item);
            foreach (FollowerRecord follower in Every(world.Followers)) Translate(follower);
            foreach (WorldActorRecord actor in Every(world.Actors)) Translate(actor.Actor);
            Translate(world.SpellObjects);
            foreach (ActiveSpellRecord spell in Every(world.ActiveSpells)) Translate(spell.SpawnedObjects);
            data.Player.Logbook?.Rename(name => NameOf(name, null));
        }

        private void Translate(List<ItemRecord> items)
        {
            foreach (ItemRecord item in Every(items)) Translate(item);
        }

        private void Translate(ItemRecord item)
        {
            if (item != null) item.DisplayName = NameOf(item.DisplayName, item.DescriptionIndex ?? _protos?.Get(item.Proto)?.Description);
        }

        private void Translate(FollowerRecord actor)
        {
            if (actor == null) return;
            actor.DisplayName = NameOf(actor.DisplayName, _protos?.Get(actor.Proto)?.Description);
            Translate(actor.Items);
        }

        private void Translate(List<SpellObjectRecord> things)
        {
            foreach (SpellObjectRecord thing in Every(things))
            {
                thing.DisplayName = NameOf(thing.DisplayName, _protos?.Get(thing.Proto)?.Description);
                Translate(thing.Items);
            }
        }

        // Two lines can have the same words in one language and not in the other, so the thing's own line goes first.
        private string NameOf(string saved, int? description)
        {
            if (string.IsNullOrEmpty(saved)) return saved;
            if (description is int line && _before.Description(line) == saved) return _now.Description(line) ?? saved;
            return _names.TryGetValue(saved, out string name) ? name : saved;
        }

        private static IEnumerable<T> Every<T>(List<T> records) where T : class
        {
            if (records == null) yield break;
            foreach (T record in records)
                if (record != null) yield return record;
        }
    }
}
