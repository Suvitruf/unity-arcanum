using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Art;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Fire and ice that hurt whoever stands in them: burning scenery, and the pictures of spells that burn.</summary>
    public sealed class Hazards
    {
        private sealed class SceneryFire
        {
            public WorldObject Body;
            public int Frames, Fps;
        }

        private readonly ISpellWorld _world;
        private readonly SpellTargets _targets;
        private readonly ObjectArt _pictures;
        private readonly ArtCache _art;
        private readonly List<SceneryFire> _fires = new List<SceneryFire>();
        private readonly Dictionary<uint, int> _framesOf = new Dictionary<uint, int>(); // by art

        internal Hazards(ISpellWorld world, SpellTargets targets, ObjectArt pictures, ArtCache art)
        {
            _world = world;
            _targets = targets;
            _pictures = pictures;
            _art = art;
        }

        private WorldState State => _world.Map.State;

        internal void Clear() => _fires.Clear();

        /// <summary>It hurts whoever stands on it.</summary>
        // object.c:2756 starts the scenery's automatic animation when it has multiple frames or an
        // animating sound. The fire goal is independent of the Unity animation display option.
        internal bool Burns(WorldObject scenery)
        {
            if ((scenery.SceneryFlags & 0x11) != 0x10) return false; // IS_FIRE, NO_AUTO_ANIMATE
            if (!_framesOf.TryGetValue(scenery.ArtId, out int frames))
            {
                frames = _art != null ? _art.FrameCount(_pictures.Find(scenery.ArtId)) : 0;
                _framesOf[scenery.ArtId] = frames;
            }
            return frames > 1 || (frames == 1 && scenery.SoundEffect != 0);
        }

        internal void Track(WorldObject obj)
        {
            if (obj.Type != ObjectType.Scenery || !Burns(obj)) return;
            foreach (SceneryFire fire in _fires) if (fire.Body == obj) return;
            ArtFile art = _art.File(_pictures.Find(obj.ArtId));
            if (art == null || art.FramesPerRotation <= 1) return;
            _fires.Add(new SceneryFire { Body = obj, Frames = art.FramesPerRotation, Fps = art.Fps > 0 ? art.Fps : 8 });
        }

        // AGupdateAnimLoopAnim advances the scenery goal even when the sprite animator is disabled.
        internal void Advance(float dt)
        {
            for (int i = _fires.Count - 1; i >= 0; i--)
            {
                SceneryFire fire = _fires[i];
                WorldObject obj = fire.Body;
                if (!obj || obj.IndexedWorld != State || (obj.SceneryFlags & 0x11) != 0x10)
                {
                    _fires.RemoveAt(i);
                    continue;
                }
                if (obj.Off || (obj.ObjectFlags & 3) != 0 || (obj.SpellFlags & 0x10000) != 0) continue;
                int before = (int)obj.FireFrame;
                float next = obj.FireFrame + dt * fire.Fps;
                obj.FireFrame = next % fire.Frames;
                for (int frame = before + 1; frame <= (int)next && obj && obj.IndexedWorld == State; frame++)
                    if (frame % fire.Frames % 3 == 1)
                        Hurt(obj, null, false, ref obj.LastFireTurn);
            }
        }

        // 0x42A720. Scenery loops have a null parent. Eye candy supplies the invocation parent.
        internal void Hurt(WorldObject hazard, WorldObject source, bool ice, ref long lastTurn)
        {
            if (!hazard || State == null) return;
            Vector2Int tile = _world.LiveTileOf(hazard);
            var victims = new List<WorldObject>();
            void Include(WorldObject obj)
            {
                if (obj && !obj.Off && !obj.IsDead && (Interaction.IsCreature(obj) || Interaction.IsItemType(obj.Type)) &&
                    _world.LiveTileOf(obj) == tile && !victims.Contains(obj)) victims.Add(obj);
            }
            List<WorldObject> onTile = State.ObjectsAt(tile);
            if (onTile != null) foreach (WorldObject obj in onTile) Include(obj);
            Include(_world.Player);
            // Moving actors can still be indexed at their previous tile.
            if (_world.Simulation) foreach (Critter actor in _world.Simulation.Active) Include(actor.Body);
            if (victims.Count == 0) return;
            int aptitude = source ? source.EnsureCritter()?.MagickAptitude ?? 0 : 0;
            int amount = (ice ? 1 : 3) + (aptitude > 0 ? 5 * aptitude / 100 - 1 : 0);
            bool spentTurn = false;
            foreach (WorldObject victim in victims)
            {
                if (!victim || victim.IsDead) continue;
                bool friendly = source == victim || _targets.PcLeaderOf(victim) == source;
                int damage = amount;
                if (!friendly)
                {
                    if (source) _world.RespondToAttack(source, victim);
                    if (!_world.Combat.TurnBasedActive || lastTurn == _world.Combat.TurnSequence)
                        continue;
                    damage *= 2;
                    spentTurn = true;
                }
                Critter critter = victim.EnsureCritter();
                var damages = new int[Weapon.DamageTypeCount];
                damages[ice ? (int)DamageType.Normal : (int)DamageType.Fire] = damage;
                if (critter != null)
                {
                    CombatStats.TryApplyDamage(critter, damages, out _, source ? source.EnsureCritter() : null, damageSource: hazard);
                    if (CombatStats.IsDead(critter)) _world.Kill(critter, source);
                }
                else _world.DamageThing(hazard, source, victim, damages, true);
            }
            if (spentTurn) lastTurn = _world.Combat.TurnSequence;
        }
    }
}
