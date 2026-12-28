using System;
using System.Collections.Generic;
using Arcanum.Magick;
using Arcanum.Runtime.Art;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>The visual effects that scripts hang on a thing and take off again: those of the spells
    /// (<c>magictech_fx_add</c>) and those of <c>Rules/ScriptEyeCandy.mes</c> (<c>script_fx_play</c>).</summary>
    public sealed class ScriptEffects
    {
        private sealed class Visual
        {
            public WorldObject Target;
            public int Number;
            public bool IsSpells;
            public Action Stop;
        }

        private readonly SpellVfxPlayer _player;
        private readonly GameTables _tables;
        private readonly ArtCache _art;
        private readonly List<Visual> _visuals = new List<Visual>(); // those that are on, to be found again

        public ScriptEffects(SpellVfxPlayer player, GameTables tables, ArtCache art)
        {
            _player = player;
            _tables = tables;
            _art = art;
        }

        /// <summary><c>SAT_PLAY_SPELL_EYE_CANDY</c>.</summary>
        /// <param name="number">Ten times the spell, and which of its effects.</param>
        public void PlayOfSpell(WorldObject target, int number)
        {
            int slot = SpellEyeCandyResolver.Pack(number);
            Play(target, slot, isSpells: true, _tables.SpellVisuals?.ResolvePacked(slot));
        }

        /// <summary><c>SAT_STOP_SPELL_EYE_CANDY</c>.</summary>
        public void StopOfSpell(WorldObject target, int number) => Stop(target, SpellEyeCandyResolver.Pack(number), isSpells: true);

        /// <summary><c>SAT_PLAY_SCRIPT_EYE_CANDY</c>.</summary>
        public void Play(WorldObject target, int number) => Play(target, number, isSpells: false, _tables.ScriptVisuals?.ResolveKey(number));

        /// <summary><c>SAT_STOP_SCRIPT_EYE_CANDY</c>.</summary>
        public void Stop(WorldObject target, int number) => Stop(target, number, isSpells: false);

        /// <summary>Takes off what hung on things that are gone.</summary>
        public void Sweep()
        {
            for (int i = _visuals.Count - 1; i >= 0; i--)
                if (!_visuals[i].Target) TakeOff(i);
        }

        private void Play(WorldObject target, int number, bool isSpells, SpellFx effect)
        {
            if (!target || _player == null || effect == null) return;
            (Sprite[] frames, float fps) = _art.Effect(effect.ArtPath, effect.Palette);
            (Sprite[] back, float backFps) = _art.Effect(effect.BackArtPath, effect.Palette);
            var visual = new Visual
            {
                Target = target,
                Number = number,
                IsSpells = isSpells,
            };
            _visuals.Add(visual);
            visual.Stop = _player.PlayFx(target.transform.position, Color.white, effect, frames, fps, back, backFps, target.transform,
                effect.Loops || !effect.Animates, onFinished: () => _visuals.Remove(visual));
        }

        private void Stop(WorldObject target, int number, bool isSpells)
        {
            for (int i = _visuals.Count - 1; i >= 0; i--)
                if (_visuals[i].Target == target && _visuals[i].Number == number && _visuals[i].IsSpells == isSpells) TakeOff(i);
        }

        private void TakeOff(int index)
        {
            Visual visual = _visuals[index];
            _visuals.RemoveAt(index);
            visual.Stop?.Invoke();
        }
    }
}
