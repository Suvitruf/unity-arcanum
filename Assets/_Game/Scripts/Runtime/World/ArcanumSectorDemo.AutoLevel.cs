using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Magick;
using Arcanum.Runtime.Character;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private readonly List<WorldObject> _levelingFollowers = new List<WorldObject>();

        /// <summary>Whether the player may choose this critter's scheme on its sheet: only a follower's, his
        /// own or a follower's follower, one told to wait included, and only with
        /// <c>GameplaySettings.FollowerSchemes</c>. These are the ones <see cref="LevelFollowers"/>
        /// levels.</summary>
        internal bool CanChooseScheme(Critter subject)
            => Gameplay.FollowerSchemes && subject is NpcCharacter && subject.Body && _playerObject
                && CombatPcLeader(subject.Body) == _playerObject;


        private const int EducatorBackground = 51;

        private void EducateFollowers()
        {
            if (_hero.BackgroundNumber != EducatorBackground || LocalCritter is not PlayerCharacter teacher) return;
            foreach (WorldObject body in DirectFollowersOf(_playerObject))
            {
                if (body.EnsureCritter() is NpcCharacter follower && Advancement.EducateFollower(teacher, follower))
                    body.StoreCritterGrowth();
            }
        }

        private void OnPlayerLevel(Critter pc)
        {
            int scheme = pc.Body ? pc.Body.AutoLevelScheme : 0;
            UI.HudMessage message = _messages.Level(pc.Level, pc.UnspentPoints);
            if (scheme != 0)
            {
                message.Third = null;
                message.BodyPlace = UI.HudMessageBody.UnderSecondLine;
                message.Body = ApplyPlayerScheme(pc, scheme);
                message.Text = message.Body;
            }
            if (!_messages.Show(message)) _events?.Ui.Raise(UiSound.LevelUp);
            // level.c:527 — every level the local player gains lights the character button.
            if (pc is PlayerCharacter player && player.IsLocal) player.Story.CharacterButtonLit = true;
        }

        private string ApplyPlayerScheme(Critter pc, int scheme)
        {
            string Line(int id) => _texts.Level(id);
            string prefix = Line(2);
            if (_tables.AutoLevel?.Rule(scheme) == null) return prefix + Line(4);
            var changes = new List<(string Name, string Value)>();
            void Record(AutoLevelKind kind, int index, int value)
            {
                string name = kind switch
                {
                    AutoLevelKind.Stat => _texts.Stat(index),
                    AutoLevelKind.BasicSkill => _texts.Skill(index),
                    AutoLevelKind.TechSkill => _texts.Skill(CritterSkills.BasicCount + index),
                    AutoLevelKind.Tech => _texts.Tech(index),
                    _ => Line(5 + index)
                };
                string text = kind == AutoLevelKind.Tech ? _messages.DegreeName(value) : value.ToString();
                int at = changes.FindIndex(entry => entry.Name == name);
                if (at >= 0) changes[at] = (name, text);
                else if (changes.Count < 10) changes.Add((name, text));
            }

            var spells = new AutoLevelSpells
            {
                CollegeLevel = college => Advancement.SpellCollegeLevel(pc, (MagickCollege)college),
                ResolvePlayerSpell = _tables.FindSpell,
                MinWillpower = SpellMinWillpower,
            };
            bool complete = AutoLevel.Apply(pc, scheme, _tables.AutoLevel, spells, false, Record);
            string purchases = changes.Count == 0 ? Line(3)
                : string.Join(", ", changes.ConvertAll(entry => entry.Name + " " + entry.Value)) + ".";
            return prefix + purchases + (complete ? " " + Line(1) : "");
        }

        /// <summary>
        /// The follower half of the engine's <c>level_recalc</c> (level.c:454): when the player's level
        /// changes, every follower (followers of followers included) and every follower told to wait nearby
        /// gains levels by <see cref="AutoLevel.FollowerLevel"/> and spends the points through its scheme.
        /// The engine gives no message or sound for this. Returns how many critters gained a level.
        /// </summary>
        public int LevelFollowers(int oldPcLevel, int newPcLevel)
        {
            AutoLevelSchemes schemes = _tables.AutoLevel;
            if (!_playerObject || schemes == null) return 0;

            _levelingFollowers.Clear();
            if (_party != null)
            {
                foreach (Critter member in _party.Members)
                {
                    WorldObject body = member?.Body;
                    if (body && body != _playerObject && body.Type == ObjectType.Npc) _levelingFollowers.Add(body);
                }
            }
            // The engine's second pass: NPCs near the player that wait on its order (they are not in the
            // follower list while waiting). "Near" is the loaded area here.
            if (_map.State != null)
            {
                foreach (WorldObject body in _map.State.Objects)
                {
                    if (!body || body.Type != ObjectType.Npc || body.IsDead) continue;
                    if ((body.NpcFlags & WorldObject.OnfAiWaitHere) == 0 || FindNpcLeader(body) != _playerObject) continue;
                    if (!_levelingFollowers.Contains(body)) _levelingFollowers.Add(body);
                }
            }

            int leveled = 0;
            foreach (WorldObject body in _levelingFollowers)
            {
                Critter critter = body.EnsureCritter();
                if (critter == null) continue;
                var spells = new AutoLevelSpells
                {
                    CollegeLevel = body.SpellCollegeLevel,
                    SetCollegeLevel = body.SetSpellCollegeLevel,
                    MinWillpower = SpellMinWillpower,
                };
                if (!AutoLevel.LevelFollower(critter, oldPcLevel, newPcLevel, body.AutoLevelScheme, schemes, spells,
                    Gameplay.NoLevelLimit)) continue;
                body.StoreCritterGrowth();
                LearnNpcSpells(body);
                leveled++;
            }
            _levelingFollowers.Clear();
            return leveled;
        }

        // A follower rebuilt from a save made before followers stored their stats starts from his generic
        // prototype. His own numbers — the auto-level scheme above all — are in his mob file on his home
        // map, named after his object id, so look it up across the maps.
        private void ApplyAuthoredMobStats(WorldObject body)
        {
            ObjectInstance mob = FindAuthoredMob(body ? body.Oid : null);
            if (mob == null) return;
            if (mob.StatBase != null) body.StatBase = mob.StatBase;
            if (mob.Effects != null)
            {
                body.AuthoredEffects = mob.Effects;
                if (mob.EffectCauses != null) body.AuthoredEffectCauses = mob.EffectCauses;
            }

            if (mob.BasicSkills != null) body.BasicSkills = mob.BasicSkills;
            if (mob.TechSkills != null) body.TechSkills = mob.TechSkills;
            if (mob.SpellTech != null) body.SpellTech = mob.SpellTech;
            if (mob.HpPoints.HasValue) body.HpPoints = mob.HpPoints.Value;
            if (mob.HpAdjustment.HasValue) body.HpAdjustment = mob.HpAdjustment.Value;
            if (mob.FatiguePoints.HasValue) body.FatiguePoints = mob.FatiguePoints.Value;
            if (mob.FatigueAdjustment.HasValue) body.FatigueAdjustment = mob.FatigueAdjustment.Value;
            if (mob.AutoLevelScheme.HasValue) body.AutoLevelScheme = mob.AutoLevelScheme.Value;
        }

        // The same for the effect list alone: a save whose follower records have the stats but were
        // written before the list was kept.
        private void ApplyAuthoredMobEffects(WorldObject body)
        {
            ObjectInstance mob = FindAuthoredMob(body ? body.Oid : null);
            if (mob?.Effects != null) body.SetAuthoredEffects(mob.Effects, mob.EffectCauses ?? body.AuthoredEffectCauses);
        }

        // maps/<map>/g_<guid>.mob for a "02-…" (GUID) object id: 8 header bytes, then the GUID.
        private ObjectInstance FindAuthoredMob(string oidKey)
        {
            if (string.IsNullOrEmpty(oidKey) || _vfs == null || _tables.Maps == null) return null;
            string[] b = oidKey.Split('-');
            if (b.Length != 24 || b[0] != "02") return null;
            string file = ("g_" + b[11] + b[10] + b[9] + b[8] + "_" + b[13] + b[12] + "_" + b[15] + b[14] + "_"
                + b[16] + b[17] + "_" + b[18] + b[19] + b[20] + b[21] + b[22] + b[23] + ".mob").ToLowerInvariant();
            foreach (MapListEntry map in _tables.Maps.Entries)
            {
                string path = "maps/" + map.Name.ToLowerInvariant() + "/" + file;
                if (!_vfs.Exists(path)) continue;
                try
                {
                    int offset = 0;
                    ObjectInstance record = ObjectInstanceReader.Read(_vfs.ReadAllBytes(path), ref offset);
                    PatchRecord(record);
                    return record;
                }
                catch (System.Exception e)
                {
                    UnityEngine.Debug.LogWarning($"[AutoLevel] could not read {path}: {e.Message}", this);
                    return null;
                }
            }
            return null;
        }

        // spell_min_willpower: the spell's authored "IQ:" value, else the default for its rank.
        private int SpellMinWillpower(int college, int rank)
        {
            if (_tables.Spells != null)
            {
                foreach (Spell spell in _tables.Spells)
                {
                    if (spell != null && !spell.IsTech && (int)spell.College == college && spell.Level == rank)
                        return spell.MinWillpower;
                }
            }
            return rank >= 1 && rank <= SpellRules.DefaultWillpowerByLevel.Length
                ? SpellRules.DefaultWillpowerByLevel[rank - 1]
                : 0;
        }
    }
}
