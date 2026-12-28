using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.UI;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // The world's half of combat_dmg: what a critical hit or miss does to bodies and their gear.
    public sealed partial class ArcanumSectorDemo : ICombatConditionHost
    {
        private const int ExplosionScriptFx = 55; // script_play_explosion_fx (0x44B8F0)
        private const int LostAmmoShots = 5;
        private const int LinePoison = 0, LineHitPoints = 1, LineFatigue = 10, LineDodge = 11; // mes/combat.mes

        void ICombatConditionHost.Stun(WorldObject body) => _spellEffects.Stun(body);

        void ICombatConditionHost.KnockDown(WorldObject body) => KnockDown(body);

        bool ICombatConditionHost.CanStillWield(WorldObject body, WorldObject item, int slot)
            => _itemRules.CheckWield(body, item, slot) == ItemRefusal.None;

        void ICombatConditionHost.DropNearby(WorldObject body, WorldObject item) => _spellEffects.DropHeldItem(body, item, nearby: true);

        bool ICombatConditionHost.DamageItem(WorldObject body, WorldObject item, int amount, WorldObject attacker)
        {
            item.HpDamage += amount;
            if (item.HpDamage < SkillActions.MaxHp(item))
            {
                CaptureItemLocation(item, body);
                return false;
            }
            BustObject(item, attacker);
            RefreshWornGear(body);
            return true;
        }

        void ICombatConditionHost.DestroyItem(WorldObject body, WorldObject item)
        {
            ConsumePersistedObject(item);
            RefreshWornGear(body);
        }

        void ICombatConditionHost.Explode(WorldObject body) => _scriptEffects.Play(body, ExplosionScriptFx);

        void ICombatConditionHost.LoseAmmunition(WorldObject body, WorldObject item, bool all)
            => Ammunition.Lose(body, WeaponResolver.FromItem(item, body.Critter), all ? -1 : LostAmmoShots, NotifyObjectConsumed, CaptureItemLocation);

        // tf_add: red over a player, yellow over the party, white over everybody else (combat.c:1524).
        void ICombatConditionHost.Report(WorldObject body, List<int> lines, bool alwaysRed)
        {
            Color color = alwaysRed ? FloatingLines.Red : StruckColor(body);
            foreach (int line in lines) FloatOver(body, _texts.Combat(line), color);
        }

        private void FloatOver(WorldObject over, string text, Color color) => FloatingLines.Add(over.transform, text, color, _settings);

        private Color StruckColor(WorldObject body) => body.Type == ObjectType.Pc ? FloatingLines.Red
            : FollowerRules.PcLeader(body, FindNpcLeader) == _playerObject && _playerObject ? FloatingLines.Yellow : Color.white;

        // 0x4B5070-0x4B520D: "5 HT 3 FT", then the poison in green. The points of fatigue alone take the place of "0 HT".
        void ICombatConditionHost.ReportPoints(WorldObject body, int hitPoints, int fatigue, int poison)
        {
            if (_settings.Floats != FloatLevel.Verbose) return;
            string text = fatigue > 0 && hitPoints <= 0 ? "" : $"{hitPoints} {_texts.Combat(LineHitPoints)}";
            if (fatigue > 0) text += $" {fatigue} {_texts.Combat(LineFatigue)}";
            FloatOver(body, text.Trim(), StruckColor(body));
            if (poison > 0) FloatOver(body, $"{_texts.Combat(LinePoison)} +{poison}", FloatingLines.Green);
        }

        // critter_kill (0x45D994) is a blow of all the hit points left.
        private void ReportScriptedKill(WorldObject body)
        {
            if (body && !body.IsDead && body.Critter != null)
                ((ICombatConditionHost)this).ReportPoints(body, Math.Max(0, body.Critter.Stats.Hp), 0, 0);
        }

        // 0x4B56B0: what a blow with bare hands cost the fists.
        void ICombatConditionHost.ReportFists(WorldObject body, int points)
        {
            if (_settings.Floats == FloatLevel.Verbose)
                FloatOver(body, $"{points} {_texts.Combat(LineHitPoints)}", FloatingLines.Red);
        }

        // 0x4B4679: a thing is told the other way round, "HT 5".
        private void ReportObjectPoints(WorldObject target, int points)
        {
            if (_settings.Floats == FloatLevel.Verbose)
                FloatOver(target, $"{_texts.Combat(LineHitPoints)} {points}", Color.white);
        }

        void ICombatConditionHost.SwitchWeapon(WorldObject body, WorldObject target) => SwitchPlayerWeapon(body, target);

        // pc_switch_weapon (0x4B83E0): the weapon broke, was knocked away or has nothing left to fire.
        internal void SwitchPlayerWeapon(WorldObject body, WorldObject target)
        {
            if (!body || body.Type != ObjectType.Pc || body.IsDead || !Gameplay.AutoSwitchWeapons) return;
            WieldBest(body, target, EquipmentSlots.Weapon);
            RefreshWornGear(body);
        }

        private void RefreshWornGear(WorldObject holder)
        {
            if (!holder) return;
            if (holder == _playerObject && _playerCtrl) _playerCtrl.Body.Wear(holder);
            holder.GetComponent<FollowerController>()?.RefreshArt();
            if (NpcCombatant.TryGet(holder, out NpcCombatant brain)) brain.RefreshArt();
        }
    }
}
