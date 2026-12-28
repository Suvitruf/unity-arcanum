using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // Explosives that are laid, not thrown (trap.c 0x4BC2E0-0x4BC780): a "trap device" whose second item
    // spell is set — dynamite, a time bomb. Using one on a tile or an object destroys the item at once
    // and, 88 game seconds later (eleven real ones), casts that spell on the tile with nobody as the
    // caster. No roll, no failure, no action points. (A trap device whose second spell is unset is a
    // spike or bear trap: another system, not here.)
    public sealed partial class ArcanumSectorDemo
    {
        private const int OgfIsTrapDevice = 0x4;             // OGF_IS_TRAP_DEVICE
        private const int DynamiteSpell = 176, TimeBombSpell = 220;
        private const int LitDynamitePrototype = 4067, TickingTimeBombPrototype = 4069; // BP_LIT_DYNAMITE 4047, BP_TICKING_TIME_BOMB 4049
        private const uint TrapPc = 0x01000000, TrapSpotted = 0x02000000; // OF_TRAP_PC, OF_TRAP_SPOTTED
        private const long FuseMs = 88000;                   // trap.c:449
        private const int DynamiteAlarmTiles = 10;           // ai.c:1232

        /// <summary>A charge that is waiting to go off: where, with which spell, and the lit thing lying
        /// there (none when it was put on an object).</summary>
        public sealed class PendingBlast
        {
            public long FireAtMs;
            public int Spell;
            public string Map;
            public int GlobalX, GlobalY;
            public string ObjectOid;
        }

        private readonly List<PendingBlast> _blasts = new List<PendingBlast>();

        /// <summary><c>trap_is_trap_device</c> (trap.c:536) with the second item spell set
        /// (<c>OBJ_F_ITEM_SPELL_2</c> other than 10000): the spell it goes off with, or −1.</summary>
        public static int TimedExplosiveSpell(WorldObject item)
        {
            if (!item || item.Type != ObjectType.Generic || (item.GenericFlags & OgfIsTrapDevice) == 0) return -1;
            return item.AdditionalItemSpells != null && item.AdditionalItemSpells.Length > 0 ? item.AdditionalItemSpells[0] : -1;
        }

        /// <summary><c>trap_use_on_obj</c> (trap.c:314, retail 0x4BC2E0). On a wall it is laid at the
        /// wall's tile; on anything else the item is simply gone and the place — where the target stands
        /// now, even if it walks off — goes up when the fuse is out. Nothing is seen there meanwhile.
        /// Dynamite and the time bomb may be used from afar, so this happens where the user stands.</summary>
        private void UseChargeOn(WorldObject user, WorldObject item, WorldObject target)
        {
            int spell = TimedExplosiveSpell(item);
            if (spell < 0 || !user || !target) return;
            Vector2Int tile = LiveTileOf(target);
            if (target.Type == ObjectType.Wall)
            {
                LayChargeAt(user, item, tile);
                return;
            }

            NotifyObjectConsumed(item);
            if (spell == DynamiteSpell) AlarmAtDynamite(user);
            ScheduleBlast(spell, tile, null);
        }

        /// <summary><c>trap_use_at_loc</c> (trap.c:366, retail 0x4BC480): the item is destroyed and, for
        /// dynamite and the time bomb, the lit thing is put on the tile — scenery that cannot be picked
        /// up, hurt or put out — marked as the party's own.</summary>
        private void LayChargeAt(WorldObject user, WorldObject item, Vector2Int tile)
        {
            int spell = TimedExplosiveSpell(item);
            if (spell < 0 || !user || !item || (item.ObjectFlags & 1u) != 0) return;
            if (!user.Inventory?.Contains(item) ?? true) return; // the goal ends if the item has left its user
            NotifyObjectConsumed(item);
            if (spell == DynamiteSpell) AlarmAtDynamite(user);
            int prototype = spell == DynamiteSpell ? LitDynamitePrototype : spell == TimeBombSpell ? TickingTimeBombPrototype : 0;
            WorldObject lit = prototype != 0 ? SpawnSpellObject(prototype, tile) : null;
            if (lit)
            {
                lit.ObjectFlags |= TrapPc | TrapSpotted;
                _permanentSpellObjects.Add(lit);
            }

            ScheduleBlast(spell, tile, lit);
        }

        // ai_notify_explosion_dynamite (ai.c:1226, retail 0x4AA0D0): everybody within ten tiles of the one
        // who lit it — not of the charge — who sees or hears him turns on him. Not the dead, the
        // mind-controlled, or his own followers. Dynamite only; a time bomb is laid in peace.
        private void AlarmAtDynamite(WorldObject user)
        {
            if (_map.State == null || user != _playerObject) return; // ai_attack on a PC; NPCs lay none yet
            Vector2Int at = LiveTileOf(user);
            foreach (WorldObject npc in new List<WorldObject>(_map.State.Objects))
            {
                if (!npc || npc.Type != ObjectType.Npc || npc.IsDead || npc.Off) continue;
                if ((npc.SpellFlags & FollowerRules.MindControlled) != 0) continue;
                if (FollowerRules.PcLeader(npc, FindNpcLeader) == user) continue;
                if (TileDistance(at, LiveTileOf(npc)) > DynamiteAlarmTiles) continue;
                if (!AiKos.Perceives(npc, user, this, AiKos.LoudnessSilent)) continue;
                RespondToAttack(user, npc, AiKos.LoudnessSilent);
            }
        }

        private void ScheduleBlast(int spell, Vector2Int tile, WorldObject lit)
        {
            Vector2Int origin = _worldDeltas.RenderOrigin;
            _blasts.Add(new PendingBlast
            {
                FireAtMs = (_timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L) + FuseMs,
                Spell = spell,
                Map = _map.Folder,
                GlobalX = tile.x + origin.x,
                GlobalY = tile.y + origin.y,
                ObjectOid = lit ? SpellObjectIdentity(lit) : null,
            });
        }

        private void ProcessBlasts()
        {
            if (_timeOfDay) ProcessBlasts(_timeOfDay.Calendar.TotalMs);
        }

        /// <summary><c>trap_timeevent_process</c> (trap.c:463, retail 0x4BC780): the spell is cast on the
        /// tile with no caster and no parent — nobody is blamed for what it does and nobody gains by it —
        /// and the lit thing is destroyed. A charge on another map waits for the party to come back; one
        /// on the current map waits for the entire target area to finish loading.</summary>
        public void ProcessBlasts(long gameMs)
        {
            if (_blasts.Count == 0 || _map.State == null || IsChangingMap) return;
            Vector2Int origin = _worldDeltas.RenderOrigin;
            for (int i = _blasts.Count - 1; i >= 0; i--)
            {
                PendingBlast blast = _blasts[i];
                if (blast.FireAtMs > gameMs || blast.Map != _map.Folder) continue;
                var tile = new Vector2Int(blast.GlobalX - origin.x, blast.GlobalY - origin.y);
                Spell spell = _tables.FindSpell(blast.Spell);
                if (!BlastAreaReady(tile, spell?.AoeRadius ?? 0)) continue;
                _blasts.RemoveAt(i);
                WorldObject lit = blast.ObjectOid != null ? FindSpellObject(blast.ObjectOid) : null;
                try
                {
                    if (spell != null) Casting.CastAt(null, spell, tile, options: CastOptions.Free | CastOptions.BypassKnowledge);
                    if (lit && (lit.ObjectFlags & 1u) == 0) NotifyObjectConsumed(lit);
                }
                catch (System.Exception e)
                {
                    ReportFault("The blast", lit, e);
                }
            }
        }

        // CollectSpellTargets uses Chebyshev distance. At a corner even a small radius can
        // reach four sectors. Wait for publication before collecting victims just once.
        private bool BlastAreaReady(Vector2Int tile, int radius)
        {
            Vector2Int first = WorldState.SectorOf(tile.x - radius, tile.y - radius);
            Vector2Int last = WorldState.SectorOf(tile.x + radius, tile.y + radius);
            Vector2Int center = WorldState.SectorOf(tile.x, tile.y);
            // A read failure defers the blast until the next map load. Do not repeatedly
            // stream its healthy neighbours while one sector remains unreadable.
            foreach (Vector2Int failed in _map.FailedSectors)
                if (failed.x >= first.x && failed.x <= last.x && failed.y >= first.y && failed.y <= last.y
                    && (failed == center || _sectors.Exists(failed.x, failed.y))) return false;
            bool ready = true;
            for (int y = first.y; y <= last.y; ++y)
            {
                for (int x = first.x; x <= last.x; ++x)
                {
                    var sector = new Vector2Int(x, y);
                    if (_map.State.IsSectorLoaded(sector)) continue;
                    // A missing neighbour outside the map has no targets.
                    if (sector != center && !_sectors.Exists(x, y)) continue;
                    RequestEventSector(sector);
                    ready = false;
                }
            }
            return ready;
        }

        private void RestoreBlasts(Saves.WorldSaveData session)
        {
            _blasts.Clear();
            if (session?.Blasts == null) return;
            foreach (Saves.BlastRecord b in session.Blasts)
                _blasts.Add(new PendingBlast { FireAtMs = b.FireAtMs, Spell = b.Spell, Map = b.Map, GlobalX = b.X, GlobalY = b.Y, ObjectOid = b.ObjectOid });
        }

        /// <summary>The charges waiting, for the console and probes: spell, tile, game seconds left,
        /// whether something lit lies there.</summary>
        public string DescribeBlasts()
        {
            if (_blasts.Count == 0) return "none";
            long now = _timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L;
            Vector2Int origin = _worldDeltas.RenderOrigin;
            var text = new System.Text.StringBuilder();
            foreach (PendingBlast b in _blasts)
            {
                if (text.Length > 0) text.Append(" | ");
                text.Append($"spell={b.Spell} tile={b.GlobalX - origin.x},{b.GlobalY - origin.y} in={(b.FireAtMs - now) / 1000}s lit={b.ObjectOid != null}");
            }

            return text.ToString();
        }
    }
}
