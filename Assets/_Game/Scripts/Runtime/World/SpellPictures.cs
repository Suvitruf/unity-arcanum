using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Art;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The pictures of the spells on things and tiles (<c>animfx_add</c>). They live apart from the spell: one that is over
    /// at once may still be burning, and what a picture was asked to report at its end lets the spell go on.
    /// </summary>
    public sealed class SpellPictures
    {
        private sealed class SpellVisual
        {
            public MaintainedSpell Run;
            public WorldObject Target;
            public SpellVisualRecord Saved;
            public Action Stop;
            public Action Complete;
            public SpellVfx Playback;
            public bool FireGoal;
        }

        private readonly ISpellWorld _world;
        private readonly Hazards _hazards;
        private readonly SpellVfxPlayer _vfx;
        private readonly GameTables _tables;
        private readonly ArtCache _art;

        private readonly List<SpellVisual> _shown = new List<SpellVisual>();
        private readonly List<SpellVisualRecord> _pending = new List<SpellVisualRecord>(); // their things are not there yet

        internal SpellPictures(ISpellWorld world, Hazards hazards, SpellVfxPlayer vfx, GameTables tables, ArtCache art)
        {
            _world = world;
            _hazards = hazards;
            _vfx = vfx;
            _tables = tables;
            _art = art;
        }

        /// <summary>The tiles where a spell burns on a piece of scenery. Null when there is none.</summary>
        internal HashSet<Vector2Int> BurningTiles()
        {
            HashSet<Vector2Int> fires = null;
            foreach (SpellVisual visual in _shown)
            {
                if (!visual.Target || visual.Target.Type != ObjectType.Scenery || visual.Target.Off
                    || (visual.Target.ObjectFlags & 3) != 0 || !visual.FireGoal) continue;
                fires ??= new HashSet<Vector2Int>();
                fires.Add(visual.Target.Tile);
            }
            return fires;
        }

        /// <summary>Shows one of the pictures of a spell, or takes it off.</summary>
        /// <param name="slot">Which of them, see <see cref="SpellFxType"/>.</param>
        /// <param name="play">The flags of its line, such as <c>Stack</c> or <c>End_Callback</c>.</param>
        internal void Play(MaintainedSpell run, int slot, WorldObject target, string play, bool remove,
            bool restoring = false, SpellVisualRecord savedVisual = null)
        {
            if (slot < 0 || slot >= run.Spell.Fx.Length) return;
            if (run.ForcedEnd && !remove)
            {
                if (HasPlayFlag(play, "End_Callback") || HasPlayFlag(play, "Callback")) run.AwaitingCallback = true;
                return;
            }
            SpellFx fx = run.Spell.Fx[slot];
            if (!remove && fx != null && fx.ArtNumber >= 0 && HasPlayFlag(play, "Check_Already"))
                foreach (SpellVisual visual in _shown)
                    if (visual.Run == run && visual.Target == target && visual.Playback &&
                        run.Spell.Fx[visual.Saved.Slot]?.ArtNumber == fx.ArtNumber) return;

            bool noId = HasPlayFlag(play, "No_ID");
            bool callback = HasPlayFlag(play, "Callback"), endCallback = HasPlayFlag(play, "End_Callback");
            SpellVisual pending = null;
            if (remove || !HasPlayFlag(play, "Stack"))
                foreach (SpellVisual visual in _shown.ToArray())
                    if ((noId || visual.Run == run) && visual.Target == target &&
                        visual.Saved.Spell == run.Spell.Id && visual.Saved.Slot == slot)
                    {
                        // animfx_add gives CALLBACK and END_CALLBACK independent goals. Replacing
                        // the former loses its reveal and leaves the hidden object untargetable.
                        if (!remove && endCallback && visual.Run == run && HasPlayFlag(visual.Saved.Play, "Callback"))
                        {
                            pending = visual;
                            continue;
                        }
                        visual.Stop?.Invoke();
                        _shown.Remove(visual);
                    }
            if (remove) return;
            bool destroy = HasPlayFlag(play, "Destroy");
            void Complete()
            {
                // Both players can finish in the same frame, in either Unity update order.
                if (pending != null && _shown.Remove(pending))
                {
                    pending.Stop?.Invoke();
                    pending.Complete?.Invoke();
                }
                if (callback || endCallback) Casting.Callback(run, endCallback);
                if (destroy) _world.CompleteDestruction(target);
            }
            if (callback || endCallback) run.AwaitingCallback = true;
            if (fx == null || _vfx == null)
            {
                if (callback || endCallback || destroy)
                {
                    if (_world.Simulation) _world.Simulation.Delay(0, Complete);
                    else Complete();
                }
                return;
            }
            (Sprite[] frames, float fps) = FramesOf(fx.ArtPath, fx.Palette);
            (Sprite[] back, float backFps) = FramesOf(fx.BackArtPath, fx.Palette);
            bool loop = fx.Loops && !callback && !endCallback && !HasPlayFlag(play, "Reverse");
            bool hazard = IsHazardGoal(play) && fx.Animates && fx.Layer != SpellFxLayer.Background && frames != null;
            var state = new SpellVisual
            {
                Run = run,
                Target = target,
                Complete = Complete,
                FireGoal = hazard,
                Saved = new SpellVisualRecord
                {
                    TargetOid = target ? target.Oid : null,
                    SourceOid = run.SourceObject ? run.SourceObject.Oid : null,
                    Spell = run.Spell.Id,
                    Map = _world.Map.Folder,
                    Slot = slot,
                    Play = play,
                    Loop = loop,
                    GlobalX = run.TargetTile?.x + _world.RenderOrigin.x,
                    GlobalY = run.TargetTile?.y + _world.RenderOrigin.y
                },
            };
            if (savedVisual != null) state.Saved = savedVisual.Clone();
            _shown.Add(state);
            Vector3 position = target ? target.transform.position :
                IsoProjection.TileToWorld(run.TargetTile?.x ?? 0, run.TargetTile?.y ?? 0, ArcanumSectorDemo.PixelsPerUnit);
            state.Stop = _vfx.PlayFx(position, SpellVfxPlayer.CollegeColor(run.Spell.College), fx, frames, fps,
                back, backFps, target ? target.transform : null, loop,
                playSound: !restoring && slot != SpellFxType.Casting,
                onFinished: () =>
                {
                    _shown.Remove(state);
                    Complete();
                }, reverse: HasPlayFlag(play, "Reverse"), randomStart: HasPlayFlag(play, "Random_Start"),
                onFrame: hazard ? frame =>
                    { if (frame % 3 == 1) _hazards.Hurt(state.Target, state.Run.Parent, HasPlayFlag(play, "Ice_Dmg"), ref state.Saved.LastDamageTurn); }
            : null,
                elapsed: savedVisual?.Elapsed ?? 0f, onStarted: playback => state.Playback = playback,
                stack: HasPlayFlag(play, "Stack") && (savedVisual == null || savedVisual.Elapsed == 0f));
            if (state.Stop == null) _shown.Remove(state); // full native subgoal stack
            // animfx ownership is independent of the VM lifetime. END removes authored slots; an
            // instant invocation may retire while its impact or permanent corpse overlay still plays.
        }

        // Ice_Dmg (0x240) shares Fire_Dmg's goal bit but selects the normal damage channel.
        internal static bool IsHazardGoal(string play) => (HasPlayFlag(play, "Fire_Dmg") || HasPlayFlag(play, "Ice_Dmg"))
            && !HasPlayFlag(play, "Callback") && !HasPlayFlag(play, "End_Callback") && !HasPlayFlag(play, "Reverse");

        private static bool HasPlayFlag(string play, string flag)
        {
            if (play == null) return false;
            foreach (string value in play.Split('|'))
                if (string.Equals(value.Trim(), flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ---- in a save ----

        internal void Capture(MaintainedSpell run, List<SpellVisualRecord> into)
        {
            into.Clear();
            foreach (SpellVisual visual in _shown)
                if (visual.Run == run) into.Add(CaptureOne(visual));
        }

        private SpellVisualRecord CaptureOne(SpellVisual visual)
        {
            SpellVisualRecord saved = visual.Saved.Clone();
            if (visual.Playback) saved.Elapsed = visual.Playback.Elapsed;
            if (visual.Target)
            {
                saved.TargetOid = _world.IdentityOf(visual.Target);
                saved.Map = _world.Map.Folder; // live visuals follow travelling party bodies onto their current map
            }
            if (visual.Run.SourceObject) saved.SourceOid = _world.IdentityOf(visual.Run.SourceObject);
            return saved;
        }

        /// <summary>Those that burn on after their spell is over.</summary>
        internal List<SpellVisualRecord> CaptureStandalone()
        {
            var saved = new List<SpellVisualRecord>();
            foreach (SpellVisualRecord pending in _pending)
                if (!_shown.Exists(live => live.Run.Ended && live.Target &&
                    live.Target.Oid == pending.TargetOid && live.Saved.Spell == pending.Spell && live.Saved.Slot == pending.Slot))
                    saved.Add(pending.Clone());
            foreach (SpellVisual visual in _shown)
                if (visual.Run.Ended && visual.Saved.Loop && visual.Target)
                    saved.Add(CaptureOne(visual));
            return saved;
        }

        /// <summary>Takes them from a save. Each is shown as soon as its thing is there.</summary>
        internal void QueueStandalone(List<SpellVisualRecord> saved)
        {
            _pending.Clear();
            if (saved != null)
                foreach (SpellVisualRecord visual in saved) _pending.Add(visual.Clone());
        }

        internal void ShowPending()
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                SpellVisualRecord saved = _pending[i];
                if (saved.Map != _world.Map.Folder) continue;
                WorldObject target = _world.Find(saved.TargetOid), source = _world.Find(saved.SourceOid);
                Spell spell = _tables.FindSpell(saved.Spell);
                if (!target || spell == null) continue;
                _pending.RemoveAt(i);
                bool exists = _shown.Exists(v => v.Run.Ended && v.Target == target &&
                    v.Saved.Spell == saved.Spell && v.Saved.Slot == saved.Slot);
                if (!exists)
                {
                    var run = new MaintainedSpell
                    {
                        Spell = spell,
                        TargetObject = target,
                        Caster = source ? source.EnsureCritter() : null,
                        SourceObject = source,
                        Ended = true
                    };
                    if (saved.GlobalX.HasValue && saved.GlobalY.HasValue)
                        run.TargetTile = new Vector2Int(saved.GlobalX.Value, saved.GlobalY.Value) - _world.RenderOrigin;
                    Play(run, saved.Slot, target, saved.Play, false, restoring: true, savedVisual: saved);
                }
            }
        }

        private (Sprite[] Frames, float Fps) FramesOf(string path, int palette)
            => _art != null ? _art.Effect(path, palette) : (null, 0f);
    }
}
