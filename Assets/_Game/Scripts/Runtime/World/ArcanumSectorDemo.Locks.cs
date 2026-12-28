using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.Sound;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Locks (documentation_unity/locks.md): the state of a lock with its two timers, the player opening a container, and
    /// what picking a lock leaves behind. A key never unlocks anything — it only lets its holder's party
    /// through; a lock opened by picking or by a script locks itself again after an hour.
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        // ai_attempt_open_container's answers, which are also the numbers of the refusal lines in
        // mes/inven_ui.mes: 1 "Locked.", 2 "You cannot open that." (jammed), 3 "This seems to be stuck."
        // (magically held), 4 "You cannot open that." (its script said no).
        public const int OpenOk = 0, OpenLocked = 1, OpenJammed = 2, OpenMagicallyHeld = 3, OpenRefusedByScript = 4;

        private const int LockPickedLine = 550, LockPickFailedLine = 551; // skill_ui.mes
        private const int LoudnessSilent = 2, LoudnessLoud = 15;          // ai.c:162, dword_5B50C0 {2, 8, 15}

        private readonly List<WorldObject> _lockTimers = new List<WorldObject>();

        /// <summary><c>object_locked_get</c>: whether the lock holds now.</summary>
        public bool IsLocked(WorldObject obj) => ObjectLocks.IsLocked(obj, HourNow);

        /// <summary><see cref="IScriptHost"/> <c>SAT_SET_LOCK_STATE</c>, and the skill's unlock —
        /// <c>object_locked_set</c> (object.c:4060, retail 0x441DD0): a lock that is opened starts the hour
        /// after which it locks itself again.</summary>
        public void SetLocked(object obj, bool locked)
        {
            if (!(obj is WorldObject wo) || !ObjectLocks.IsLockable(wo)) return;
            if (wo.Locked && !locked) ScheduleLockEvent(wo, ref wo.RelockAtMs, ObjectLocks.RelockDelayMs);
            wo.Locked = locked;
            if (LogPortals) Debug.Log($"[Script] SET_LOCK_STATE '{wo.DisplayName}' @ {wo.Tile} locked={locked}", this);
        }

        /// <summary><c>object_jammed_set</c> (object.c:4117, retail 0x441F10): a lock that gets jammed
        /// starts the day after which it works again.</summary>
        public void SetJammed(WorldObject obj, bool jammed)
        {
            if (!ObjectLocks.IsLockable(obj)) return;
            bool was = (ObjectLocks.Flags(obj) & ObjectLocks.Jammed) != 0;
            if (!was && jammed) ScheduleLockEvent(obj, ref obj.UnjamAtMs, ObjectLocks.UnjamDelayMs);
            ObjectLocks.SetFlag(obj, ObjectLocks.Jammed, jammed);
        }

        // Keep the original save slots for the first two deadlines. Every later transition
        // has its own event, even if an earlier event will change the same lock first.
        private void ScheduleLockEvent(WorldObject obj, ref long at, long delayMs)
        {
            long due = (_timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L) + delayMs;
            if (at == 0) at = due;
            else (obj.AdditionalLockEvents ??= new List<long>()).Add(due);
            TrackLockTimer(obj);
        }

        private static bool HasLockEvents(WorldObject obj)
            => obj.RelockAtMs > 0 || obj.UnjamAtMs > 0 || obj.AdditionalLockEvents?.Count > 0;

        private void TrackLockTimer(WorldObject obj)
        {
            if (HasLockEvents(obj) && !_lockTimers.Contains(obj)) _lockTimers.Add(obj);
        }

        private void ProcessLockTimers()
        {
            if (_timeOfDay) ProcessLockTimers(_timeOfDay.Calendar.TotalMs);
        }

        /// <summary>Fires the lock events that are due — also those that came due while their sector was
        /// away (they are tracked again when the object is materialized).</summary>
        public void ProcessLockTimers(long gameMs)
        {
            for (int i = _lockTimers.Count - 1; i >= 0; i--)
            {
                WorldObject obj = _lockTimers[i];
                if (!obj)
                {
                    _lockTimers.RemoveAt(i);
                    continue;
                }

                try
                {
                    FireLockEvents(obj, gameMs);
                }
                catch (System.Exception e)
                {
                    ReportFault("The lock", obj, e);
                }
                if (!HasLockEvents(obj)) _lockTimers.RemoveAt(i);
            }
        }

        private void FireLockEvents(WorldObject obj, long gameMs)
        {
            if (obj.RelockAtMs > 0 && obj.RelockAtMs <= gameMs)
            {
                obj.RelockAtMs = 0;
                LockEventFired(obj);
            }

            if (obj.UnjamAtMs > 0 && obj.UnjamAtMs <= gameMs)
            {
                obj.UnjamAtMs = 0;
                LockEventFired(obj);
            }

            List<long> extra = obj.AdditionalLockEvents;
            if (extra == null) return;
            for (int j = extra.Count - 1; j >= 0; j--)
            {
                if (extra[j] > gameMs) continue;
                extra.RemoveAt(j);
                LockEventFired(obj);
            }
            if (extra.Count == 0) obj.AdditionalLockEvents = null;
        }

        // object_lock_timeevent_process (object.c:4094, retail 0x441E90). One event type serves both
        // delays, so either does all of it: locked, un-jammed, an open door shut, an open chest's art back.
        private void LockEventFired(WorldObject obj)
        {
            obj.Locked = true;
            ObjectLocks.SetFlag(obj, ObjectLocks.Jammed, false);
            if (obj.Type == ObjectType.Portal)
            {
                if (obj.IsOpen && !obj.PortalAnimating)
                {
                    Interaction.ToggleDoor(obj, _map.State, RefreshWalkabilityOverlay);
                    NotifyPortalToggled(obj, false);
                }
            }
            else if (ArtFrameOf(obj) == 1)
            {
                StepArtFrame(obj, -1);
            }
        }

        private static int ArtFrameOf(WorldObject obj) => (int)((obj.ArtId >> ArtFrameShift) & ArtFrameMask);

        /// <summary><c>ai_attempt_open_container</c> (ai.c:3833, retail 0x4AED80): may this critter open
        /// the container, and if not, why (<see cref="OpenLocked"/> …). A key in the party lets it pass
        /// and leaves the lock as it is.</summary>
        public int AttemptOpenContainer(WorldObject actor, WorldObject container)
        {
            if (!container || container.Type != ObjectType.Container) return OpenOk;
            if (container.PrototypeNumber == WorldObject.JunkPilePrototype) return OpenOk;
            uint flags = container.ContainerFlags;
            if ((flags & ObjectLocks.Busted) != 0) return OpenOk;
            if (!RunAttachedScript(actor, container, Sap.Unlock) || !container) return OpenRefusedByScript;
            flags = container.ContainerFlags;
            if ((flags & ObjectLocks.Jammed) != 0) return OpenJammed;
            if ((flags & ObjectLocks.MagicallyHeld) != 0) return OpenMagicallyHeld;
            if (IsLocked(container) && !PartyHoldsKey(actor, container.KeyId)) return OpenLocked;
            return OpenOk;
        }

        /// <summary>The player uses a container (the loot half of <c>AG_USE_OBJECT</c>: <c>sub_572370</c>,
        /// inven_ui.c:526). The lock is asked first; a refusal is said in the message window and rattles.
        /// Then the container's own use script may still refuse — with the rattle and no word. Otherwise
        /// it opens: its art to the open frame, the open sound, the loot window.</summary>
        public void OpenContainerAsPlayer(WorldObject container)
        {
            if (!container || !_playerObject) return;
            // sub_572370 (inven_ui.c:538-563): the player, alive, turns to it and must see it.
            if (!PlayerSeesForInventory(container)) return;
            int refusal = AttemptOpenContainer(_playerObject, container);
            if (refusal != OpenOk)
            {
                _messages.Warn(_texts.Inventory(refusal)); // inven_ui.c:575
                PlayObjectSound(container, PortalSound.Locked);
                return;
            }

            if (container.UseScriptNum > 0 && !RunUseScript(container, _playerObject))
            {
                if (container) PlayObjectSound(container, PortalSound.Locked);
                return;
            }

            if (!container) return;
            if (ArtFrameOf(container) == 0) StepArtFrame(container, 1); // sub_572640
            OpenLoot(container);
        }

        /// <summary>The player loots a body (<c>sub_572370</c>, inven_ui.c:538-563): alive, turned to it,
        /// and with nothing between them.</summary>
        public void LootBodyAsPlayer(WorldObject body)
        {
            if (!body || !_playerObject || !PlayerSeesForInventory(body)) return;
            OpenLoot(body);
        }

        /// <summary>The loot window closed (inven_ui.c:1122, retail 0x573440): an open container shuts —
        /// its art back and the close sound — unless it is a sticky one.</summary>
        public void ContainerClosed(WorldObject container)
        {
            // A junk pile that was emptied, or left with one thing, while it was looked into goes now.
            if (container && container == _pileLookedInto)
            {
                _pileLookedInto = null;
                CollapseJunkPile(container);
                if (!container) return;
            }

            if (!container || container.Type != ObjectType.Container) return;
            if (ArtFrameOf(container) != 1 || (container.ContainerFlags & ObjectLocks.Sticky) != 0) return;
            StepArtFrame(container, -1);
            _events?.World.RaiseContainerToggled(container, false);
        }

        // intgame.c's examine of a door or a container: jammed, magically held, locked, unlocked — the
        // first that applies (intgame.mes 26, 27, 9, 10).
        private string LockStateText(WorldObject obj)
        {
            uint flags = ObjectLocks.Flags(obj);
            int line = (flags & ObjectLocks.Jammed) != 0 ? 26 : (flags & ObjectLocks.MagicallyHeld) != 0 ? 27 : IsLocked(obj) ? 9 : 10;
            string text = _texts.Interface(line);
            return string.IsNullOrEmpty(text) ? (line == 10 ? "Unlocked" : "Locked") : text;
        }

        /// <summary>The rattle of a lock that does not give (<c>OBJ_F_SOUND_EFFECT + 2</c>).</summary>
        public void RattleLock(WorldObject obj)
        {
            if (obj) PlayObjectSound(obj, PortalSound.Locked);
        }

        private void PlayObjectSound(WorldObject obj, PortalSound sound)
        {
            int id = SfxSelect.ObjectSound(obj.SoundEffect, (int)sound);
            if (id > 0) _audio?.PlayAt(id, obj.transform.position);
        }

        // skill.c:1970-1988, a pick of a lock that held: the guards hear of it — a success as an offence
        // outright, a failure as one to warn about, both at the quietest loudness — and whoever did it for
        // the player is told how it went.
        private void LockPickAttempted(Critter source, WorldObject target, bool failed)
        {
            if (source?.Body) NotifyPropertyGuards(source.Body, target, failed, LoudnessSilent);
            SkillFeedback(source, failed ? LockPickFailedLine : LockPickedLine, !failed);
        }

        // skill.c:1993-2002, a pick of an open lock that succeeded: it is locked now, and only the player
        // itself is told.
        private void LockMade(Critter source, WorldObject target)
        {
            if (source?.Body == _playerObject) SkillFeedback(source, LockPickedLine, true);
        }
    }
}
