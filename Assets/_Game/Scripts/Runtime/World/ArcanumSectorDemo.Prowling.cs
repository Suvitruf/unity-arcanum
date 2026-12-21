using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Prowling (engine <c>critter_set_concealed</c>, critter.c:1682, and its readers in ai.c and skill.c).
    /// <para>Concealment is two bits of the critter flags, set and cleared together for a critter and all
    /// of its followers, and a pose: the crouch while standing, the stealth walk while moving. Nothing
    /// is rolled. Each time somebody looks or listens (<see cref="AiKos.SeeShortfall"/>,
    /// <see cref="AiKos.HearShortfall"/>), the prowler's effectiveness less the difficulty of the moment
    /// is the share of the observer's Perception that is taken away (<see cref="ProwlingAdvantage"/>).</para>
    /// <para>The one who attacks or casts stays concealed; being attacked — hit or missed, oneself or a
    /// follower — reveals the whole party (<c>ai_attack</c>, ai.c:962).</para>
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        private const int SkillButtonProwling = 0;
        private const int SkillProwling = 6;                    // SKILL_PROWLING
        internal const int ConcealAnim = 5;                      // TIG_ART_ANIM_CONCEAL_FIDGET
        private const int ProwlingStateCaption = 37;            // intgame.mes: 37 the caption, 38 Safe … 42 Aware!!!
        private const int ConcealedBits = WorldObject.OcfConcealed | WorldObject.OcfMovingSilently;

        private SkillActionEnvironment _prowlingEnvironment;

        /// <summary><c>critter_is_concealed</c> (critter.c:1670).</summary>
        public static bool IsConcealed(WorldObject critter)
            => critter && (critter.Type == ObjectType.Pc || critter.Type == ObjectType.Npc)
               && (critter.CritterFlags & WorldObject.OcfConcealed) != 0;

        /// <summary>The skill bar's first button (<c>skill_ui_preprocess</c> case 0, skill_ui.c:190): the
        /// player and its followers hide, or stop hiding. It costs nothing and asks nothing.</summary>
        public void ToggleProwling()
        {
            if (_playerObject) SetConcealed(_playerObject, !IsConcealed(_playerObject));
        }

        /// <summary><c>critter_set_concealed</c> (retail 0x45EE30): the critter, and every follower of it
        /// down the chain.</summary>
        public void SetConcealed(WorldObject critter, bool concealed)
        {
            if (!critter) return;
            SetConcealedAlone(critter, concealed);
            foreach (WorldObject follower in AllFollowersOf(critter))
                if (follower) SetConcealedAlone(follower, concealed);
        }

        // critter_set_concealed_internal (retail 0x45EE90): whatever the critter was doing is dropped; a
        // body that has no crouch stays as it is — the flag is NOT set for it; both bits go together.
        private void SetConcealedAlone(WorldObject critter, bool concealed)
        {
            if (critter.Type != ObjectType.Pc && critter.Type != ObjectType.Npc) return;
            if (critter == _playerObject && _playerCtrl) _playerCtrl.DropEverything();
            if (concealed && !HasConcealArt(critter)) return;
            if (concealed) critter.CritterFlags |= ConcealedBits;
            else critter.CritterFlags &= ~ConcealedBits;
            RefreshStance(critter);
        }

        // critter_conceal_aid (0x45EFA0): the body's art for the crouch must exist.
        private bool HasConcealArt(WorldObject critter)
        {
            uint art = CritterArtResolver.WithAnimRotation(critter.ArtId, ConcealAnim, FacingOf(critter)) & ~(0x1Fu << 14);
            return TryLoadCombatAnim(art, out Sprite[] frames, out _) && frames != null && frames.Length > 0;
        }

        // The pose follows the flag: the standing clip of a concealed critter is the crouch.
        private void RefreshStance(WorldObject critter)
        {
            if (critter == _playerObject)
            {
                if (_playerCtrl) _playerCtrl.RefreshStance();
                return;
            }

            if (critter.IsDead || !critter.View) return;
            if (critter.TryGetComponent(out FollowerController follower) && follower.enabled)
            {
                follower.RefreshArt();
                return;
            }
            if (critter.TryGetComponent(out SpriteFrameAnimator animator) && animator.IsPlayingOnce) return;
            uint art = CritterArtResolver.WithAnimRotation(critter.ArtId, StandAnimOf(critter), FacingOf(critter));
            if (!TryLoadCombatAnim(art, out Sprite[] frames, out float fps) || frames.Length == 0) return;
            if (!animator) animator = critter.gameObject.AddComponent<SpriteFrameAnimator>();
            animator.SetClip(frames, fps, artId: art);
        }

        // sub_426E80 and sub_42AFB0: only an NPC in the crouch stands up before a goal.
        // A follower of a hidden leader retains the flag and crouches again on returning to idle.
        internal void BeginNpcAction(WorldObject actor, SpriteFrameAnimator animator = null)
        {
            if (!actor || actor.Type != ObjectType.Npc || !IsConcealed(actor) || actor.IsDead) return;
            if (!animator) actor.TryGetComponent(out animator);
            uint art = animator ? animator.CurrentArt ?? actor.ArtId : actor.ArtId;
            if (((art >> 6) & 31) != ConcealAnim || IsConcealed(FindNpcLeader(actor))) return;
            SetConcealed(actor, false);
        }

        /// <summary>A critter's standing animation: the crouch for a concealed one (the goal cleanup
        /// <c>sub_42B090</c>, anim.c:8095).</summary>
        public static int StandAnimOf(WorldObject critter) => IsConcealed(critter) ? ConcealAnim : 0;

        /// <summary><c>ai_attack</c> (ai.c:957, retail 0x4A97F2): whoever is attacked stops hiding, with
        /// its whole party — the player that leads it, and all who follow.</summary>
        private void RevealAttacked(WorldObject victim)
        {
            if (!victim || (victim.Type != ObjectType.Pc && victim.Type != ObjectType.Npc)) return;
            WorldObject head = victim.Type == ObjectType.Npc ? FollowerRules.PcLeader(victim, FindNpcLeader) : null;
            if (!head) head = victim;
            if (IsConcealed(head)) SetConcealed(head, false);
        }

        /// <summary>The secondary button with nothing aimed, out of combat mode (intgame.c:2766): a
        /// concealed player that is doing nothing stops hiding.</summary>
        public void RevealOnSecondaryClick(bool idle)
        {
            if (idle && _playerObject && !CombatEngaged && IsConcealed(_playerObject)) SetConcealed(_playerObject, false);
        }

        // dialog_ui.c:195: a conversation reveals both who speak.
        private void RevealForDialog(WorldObject npc)
        {
            if (IsConcealed(_playerObject)) SetConcealed(_playerObject, false);
            if (IsConcealed(npc)) SetConcealed(npc, false);
        }

        // ---- what the observers' tests ask of the world (AiKos.SeeShortfall / HearShortfall) ----

        internal Vector2Int LiveTile(WorldObject critter) => critter == _playerObject ? PlayerTile : LiveTileOf(critter);

        internal int FacingOf(WorldObject critter)
            => critter == _playerObject && _playerCtrl ? _playerCtrl.Facing : CritterArtResolver.RotationOf(critter.ArtId);

        /// <summary><c>sub_4ADE00</c> (ai.c:3308): whether anything stands in the straight line — a wall,
        /// a shut door, a thing that cannot be shot through, including a living creature.</summary>
        internal bool SightBlocked(Vector2Int from, Vector2Int to, WorldObject target)
        {
            if (_worldState == null || from == to) return false;
            SpellGeometry.Trace(from, to, _worldState.SightObjectsAt, target, false, true, out _, out WorldObject blocker);
            return blocker;
        }

        /// <summary><c>sub_4AF640</c> (ai.c:4138): what walls, shut doors and soundproof floors between
        /// two tiles take off the reach of a sound.</summary>
        internal int SoundCostBetween(Vector2Int from, Vector2Int to)
            => _worldState == null ? 0 : SpellGeometry.SoundCost(from, to, _worldState.ObjectsAt, IsSoundproofTile);

        // tile_is_soundproof (tile.c:193): the flag of the tile's name in art/tile/tilename.mes.
        private bool IsSoundproofTile(Vector2Int tile)
        {
            if (!_terrainTiles.TryGetValue(WorldState.SectorOf(tile.x, tile.y), out uint[] tiles)) return false;
            if (EnsureTileNameTable() == null) return false;
            Vector2Int local = WorldState.OffsetInSector(tile.x, tile.y);
            uint aid = tiles[local.y * WorldState.SectorSize + local.x];
            if (ArtId.Type(aid) != ArtId.TypeTile) return false;
            return (_tileNameTable.FlagsOf(Formats.Tiles.TileArtId.Num1(aid), Formats.Tiles.TileArtId.TileType(aid),
                Formats.Tiles.TileArtId.Flippable1(aid)) & Formats.Tiles.TileFlags.Soundproof) != 0;
        }

        /// <summary>The share of an observer's Perception, in percent, that a concealed critter's
        /// Prowling takes away when the observer looks (<paramref name="seeing"/>) or listens: the
        /// skill's effectiveness against that observer less the difficulty of the moment, 0 to 100
        /// (ai.c:4035 and :4107, retail 0x4AF34B and 0x4AF539).</summary>
        internal int ProwlingAdvantage(WorldObject prowler, WorldObject observer, bool seeing)
        {
            Critter hidden = prowler ? prowler.EnsureCritter() : null;
            Critter watcher = observer ? observer.EnsureCritter() : null;
            if (hidden == null || watcher == null) return 0;
            _prowlingEnvironment ??= new SkillActionEnvironment
            {
                Luminance = obj => SkillLuminance?.Invoke(obj) ?? ObjectSkillLuminance(obj),
                HasDarkSight = HasDarkSight,
                SightCover = SightCover,
            };
            int effectiveness = SkillActions.Effectiveness(hidden, SkillProwling, watcher);
            int difficulty = SkillActions.ProwlingDifficulty(hidden, observer, seeing, _prowlingEnvironment);
            return Mathf.Clamp(effectiveness - difficulty, 0, 100);
        }

        /// <summary>skill.c:2298: the target neither sees the one acting on it, nor hears it at an
        /// ordinary loudness.</summary>
        internal bool IsUnawareOf(WorldObject target, WorldObject actor)
            => target && actor && AiKos.SeeShortfall(target, actor, this) != 0
               && AiKos.HearShortfall(target, actor, this, AiKos.LoudnessNormal) != 0;

        // skill.c:2298 (retail 0x4C8696): the "unaware" ease of a to-hit roll — for a target that is not
        // in combat mode. With ordinary hearing never short of three tiles, it is a shot from afar.
        private bool IsUnawareTarget(WorldObject target, WorldObject attacker)
            => target && attacker && (target.CritterFlags & CombatScriptCallbacks.CombatModeFlag) == 0
               && IsUnawareOf(target, attacker);

        /// <summary><c>critter_can_backstab</c> (retail 0x45F9D0) and the context around it
        /// (combat.c:370): a melee strike by somebody with any Backstab at all, with a dagger — or, from
        /// Expert on, a sword, an axe or a two-handed sword — at a target that does not face the
        /// attacker. It is the greater kind when the target neither sees the attacker nor hears it as
        /// something silent.</summary>
        internal Backstab BackstabOn(WorldObject attacker, WorldObject target, Weapon weapon, WorldObject item)
        {
            const int Dagger = 2, Sword = 3, Axe = 4, TwoHandedSword = 7; // TIG_ART_WEAPON_TYPE_*
            Critter actor = attacker ? attacker.EnsureCritter() : null;
            if (actor == null || !target || target.EnsureCritter() == null || weapon == null || weapon.Skill != WeaponSkill.Melee) return Backstab.None;
            if (Advancement.SkillLevel(actor, BasicSkill.Backstab) == 0 || !item) return Backstab.None; // never with bare hands
            Vector2Int from = LiveTile(target), to = LiveTile(attacker);
            if (from == to) return Backstab.None;
            int delta = (IsoProjection.DirNearest(to.x - from.x, to.y - from.y) - FacingOf(target) + 8) % 8;
            if (delta < 3 || delta > 5) return Backstab.None; // the target faces the attacker
            int kind = item.UseArtId.HasValue && ArtId.Type(item.UseArtId.Value) == ArtId.TypeItem ? (int)((item.UseArtId.Value >> 6) & 0xF) : 0;
            bool blade = kind == Dagger || (actor.Skills.BasicTraining(BasicSkill.Backstab) >= SkillTraining.Expert
                && (kind == Sword || kind == Axe || kind == TwoHandedSword));
            if (!blade) return Backstab.None;
            return AiKos.SeeShortfall(target, attacker, this) != 0
                && AiKos.HearShortfall(target, attacker, this, AiKos.LoudnessSilent) != 0 ? Backstab.Unaware : Backstab.Positional;
        }

        private bool HasDarkSight(Critter actor)
            => actor?.Body && ((actor.Body.CritterFlags2 & 0x800u) != 0
                || (actor.Body == _playerObject && _playerBackground != null && _playerBackground.Index == 78));

        // The line from the observer to the prowler: −1 when something stands in it, else what the
        // things along it are worth as cover (20 for each that gives cover and can be seen through, 50
        // for each that can be shot through but not seen through; object.c:3115).
        internal int SightCover(WorldObject observer, WorldObject prowler)
        {
            if (_worldState == null) return 0;
            Vector2Int from = LiveTile(observer), to = LiveTile(prowler);
            if (from == to) return 0;
            SpellGeometry.Trace(from, to, _worldState.SightObjectsAt, prowler, false, true, out int cover, out WorldObject blocker);
            return blocker ? -1 : cover;
        }

        // ---- what the player is shown ----

        /// <summary>The line that takes the place of an NPC's reaction under the pointer while the player
        /// is concealed (<c>intgame_examine_critter</c>, intgame.c:6448, retail 0x554181): how many
        /// tiles the player is outside the nearer of the NPC's sight and of its hearing of something
        /// silent — "Prowling state: Safe" down to "Aware!!!". Null when the player is not concealed.</summary>
        public string ProwlingStateLine(WorldObject npc)
        {
            if (!npc || npc.Type != ObjectType.Npc || !IsConcealed(_playerObject)) return null;
            int margin = ProwlingMargin(npc);
            string caption = MesLine(ref _intgameMes, "mes/intgame.mes", ProwlingStateCaption);
            string state = MesLine(ref _intgameMes, "mes/intgame.mes", ProwlingStateCaption + 1 + (4 - Mathf.Min(margin, 4)));
            return $"{caption}: {state}";
        }

        /// <summary>0 when the NPC is aware of the concealed player, up to 4 ("safe").</summary>
        public int ProwlingMargin(WorldObject npc)
        {
            int see = AiKos.SeeShortfall(npc, _playerObject, this);
            int margin = see == 0 ? 0 : Mathf.Min(AiKos.HearShortfall(npc, _playerObject, this, AiKos.LoudnessSilent), see);
            if (margin == 0 && (npc.CritterFlags & 0x1000) != 0) margin = 1; // a sleeper is never "aware"
            return Mathf.Min(margin, 4);
        }

        /// <summary>For the developer tools: the world's answer to an attack on somebody
        /// (<c>ai_attack</c>), without a blow being struck.</summary>
        public void DevAttacked(WorldObject attacker, WorldObject victim, bool accidental = false)
            => RespondToAttack(attacker, victim, accidental: accidental);

        /// <summary>For the developer tools: how an NPC stands to the player — the two shortfalls and
        /// the two shares the player's Prowling takes.</summary>
        public string DescribeProwling(WorldObject npc)
        {
            if (!_playerObject) return "no player";
            Critter pc = LocalCritter;
            int followers = 0, hidden = 0;
            foreach (WorldObject follower in AllFollowersOf(_playerObject))
            {
                if (!follower) continue;
                followers++;
                if (IsConcealed(follower)) hidden++;
            }

            string own = $"concealed={IsConcealed(_playerObject)} flags={_playerObject.CritterFlags & ConcealedBits}"
                + $" followers={hidden}/{followers}"
                + $" stand={(_playerCtrl ? _playerCtrl.DescribeClip() : "?")}"
                + $" gait={CritterMovement.Gait(_playerObject, pc, true)} shadow={!IsConcealed(_playerObject)}";
            if (!npc) return own;
            return own + $" see={AiKos.SeeShortfall(npc, _playerObject, this)}"
                + $" hear={AiKos.HearShortfall(npc, _playerObject, this, IsConcealed(_playerObject) ? AiKos.LoudnessSilent : AiKos.LoudnessNormal)}"
                + $" seeShare={ProwlingAdvantage(_playerObject, npc, true)} hearShare={ProwlingAdvantage(_playerObject, npc, false)}"
                + $" distance={TileDistance(LiveTile(npc), PlayerTile)} noticed={AiKos.Perceives(npc, _playerObject, this, IsConcealed(_playerObject) ? AiKos.LoudnessSilent : AiKos.LoudnessNormal)}"
                + $" wall={SoundCostBetween(LiveTile(npc), PlayerTile)} blocked={SightBlocked(LiveTile(npc), PlayerTile, _playerObject)}"
                + $" npcConcealed={IsConcealed(npc)} state='{ProwlingStateLine(npc)}'";
        }
    }
}
