using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Sleeping and waiting — the engine's sleep_ui.c. The menu opens from the HUD's rest button or its
    /// key: in the wilderness it is the sleep menu, in a town whose map allows it the wait menu (time
    /// passes, nobody heals), and in any other town it is refused. A choice runs an hour at a time: the
    /// clock jumps, the party heals, and the wake conditions are tested.
    /// <para>A bed (scenery of the BEDS art kind) opens the sleep menu wherever it stands, if its use
    /// script allows it — an inn's bed that was paid for, the PC's own house — and doubles the healing.
    /// The sleeper is in the bed while the menu is up: hidden, asleep, the bed's art one frame on.</para>
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        private const int SleepLineFirst = 0;        // sleepui.mes 0–7: 1, 2, 4, 8 hours, one day, morning, evening, healed
        private const int WaitLineFirst = 12;        // sleepui.mes 12–18: the same without "until healed"
        private const int SleepLineNeedInn = 8;      // "You must find an inn and pay for a bed…" — the bed's script said no
        private const int SleepLineBedTaken = 10;    // the bed has somebody in it
        private const int SleepLineUnconscious = 11; // "You are unconscious already."
        private const int SleepLineCannotWait = 20;  // "You cannot wait here."
        private const int MorningHour = 7, EveningHour = 20; // sleep_ui.c: the hour "until morning / evening" stops at
        private const float RestStepSeconds = 0.2f;  // real time between two slept hours (0x57B7F0)
        private const int GameSecondsPerHour = 3600;

        // The event parameter of a choice: hours to go, or -1 morning, -2 evening, -3 healed.
        private static readonly int[] RestChoices = { 1, 2, 4, 8, 24, -1, -2, -3 };
        private const int UntilMorning = -1, UntilEvening = -2, UntilHealed = -3;

        private const uint OfDontDraw = 0x100;       // OF_DONTDRAW
        private const int ArtFrameMask = 0x1F;       // five bits at ArtFrameShift

        private bool _isRestMenuOpen, _isWaitMenu, _isResting;
        private WorldObject _restBed;                // the bed the PC lies in while the menu is up
        private int _restRemaining;
        private float _restNextStep;

        /// <summary>The rest menu is up (it stays up while the party sleeps).</summary>
        public bool RestMenuOpen => _isRestMenuOpen;

        /// <summary>The party is asleep or waiting: the screen is dark and the hours run.</summary>
        public bool IsResting => _isResting;

        /// <summary>The rows of the open menu, top to bottom.</summary>
        public IReadOnlyList<string> RestMenuLabels()
        {
            int first = _isWaitMenu ? WaitLineFirst : SleepLineFirst;
            int count = _isWaitMenu ? RestChoices.Length - 1 : RestChoices.Length;
            var labels = new List<string>(count);
            for (int i = 0; i < count; i++) labels.Add(MesLine(ref _sleepUiMes, "mes/sleepui.mes", first + i));
            return labels;
        }

        /// <summary>The player uses a bed: the sleep interface with the bed, and its refusal shown.</summary>
        public void UseBed(WorldObject bed)
        {
            string refusal = ToggleRestMenu(bed);
            ShowHudWarning(refusal); // sleep_ui.c:262-330
        }

        /// <summary>The rest button or key, or a bed being used (<c>ui_sleep_toggle</c>, sleep_ui.c:234,
        /// retail 0x57B180): closes an open menu — waking the party — or opens it. Returns the line to
        /// show when it is refused, else null.</summary>
        public string ToggleRestMenu(WorldObject bed = null)
        {
            Critter pc = LocalCritter;
            if (pc == null || CombatStats.IsDead(pc)) return null;
            if (_isRestMenuOpen)
            {
                CloseRestMenu();
                return null;
            }

            if (CombatStats.IsUnconscious(pc)) return MesLine(ref _sleepUiMes, "mes/sleepui.mes", SleepLineUnconscious);

            // No bed: where the sector belongs to a town map, the town decides — time may only be passed
            // there (wait mode) if its map says so, and never slept away. A bed is slept in wherever it is.
            bool waiting = false;
            int townMap = bed ? TownMapTable.None : CurrentTownMap;
            if (townMap != TownMapTable.None)
            {
                if (TownMaps == null || !TownMaps.IsWaitable(townMap))
                    return MesLine(ref _sleepUiMes, "mes/sleepui.mes", SleepLineCannotWait);
                waiting = true;
            }

            if (!LeaveCombatModeFor()) return CannotRestInCombatText;
            if (bed)
            {
                // The bed's use script must take the use upon itself (skip the default); a bed with no
                // script at all therefore refuses, like an inn's bed that was not paid for.
                if (RunUseScript(bed, _playerObject)) return MesLine(ref _sleepUiMes, "mes/sleepui.mes", SleepLineNeedInn);
                if (!EnterBed(_playerObject, bed)) return MesLine(ref _sleepUiMes, "mes/sleepui.mes", SleepLineBedTaken);
                _restBed = bed;
            }

            // sleep_ui.c:342 — only now, with every refusal behind it, does the interface go back to its
            // main mode: a refused rest leaves the open window and an aim as they are.
            ReturnToMainMode();
            _isWaitMenu = waiting;
            _isRestMenuOpen = true;
            return null;
        }

        /// <summary>A row of the menu was chosen (0x57B710): the screen goes dark, direct followers hear
        /// that their leader sleeps, the PC's maintained spells end, and the hours start to run.</summary>
        public void BeginRest(int row)
        {
            Critter pc = LocalCritter;
            int rows = _isWaitMenu ? RestChoices.Length - 1 : RestChoices.Length;
            if (!_isRestMenuOpen || pc == null || row < 0 || row >= rows) return;

            _restRemaining = RestChoices[row];
            _isResting = true;
            _restNextStep = float.PositiveInfinity; // the first hour waits for the dark
            UI.ScreenFader.Instance.FadeOut(FadeSeconds, () => _restNextStep = Time.unscaledTime);
            foreach (WorldObject follower in new List<WorldObject>(DirectFollowersOf(_playerObject)))
                if (follower) RunAttachedScript(_playerObject, follower, Sap.LeaderSleeping);
            Casting.Maintenance?.EndAll(pc);
        }

        // One slept (or waited) hour at a time, 200 ms of real time apart.
        private void TickRest()
        {
            // intgame.c:4950: the menu is one of the interface's modes — a window opened over it, or
            // something being aimed, closes it.
            if (_isRestMenuOpen && !_isResting && ((_windows != null && _windows.HasOpenWindows())
                || IsTargetingSpell || IsTargetingThrow || IsTargetingItem || IsTargetingSkill || IsAimingRepair))
                CloseRestMenu();

            if (!_isResting || Time.unscaledTime < _restNextStep) return;
            _restNextStep = Time.unscaledTime + RestStepSeconds;
            Critter pc = LocalCritter;
            if (pc == null || !_timeOfDay)
            {
                CloseRestMenu();
                return;
            }

            _timeOfDay.Skip(1f);
            if (!_isWaitMenu)
            {
                int hours = _restBed ? 2 : 1; // a bed heals twice as fast (sleep_ui.c:606)
                RestingHeal(pc, hours);
                foreach (WorldObject follower in AllFollowersOf(_playerObject))
                    if (follower && !follower.IsDead) RestingHeal(follower.EnsureCritter(), hours);
            }

            // What the hour's jump of the clock does besides, sleeping or waiting: overdue fatigue
            // recovery and poison ticks; then the encounter roll, which wakes the party on a hit.
            _sim?.ClockJumped(GameSecondsPerHour);
            CheckRestEncounter();
            if (CombatStats.IsDead(pc) || _pendingEncounter != null || !RestGoesOn(pc))
                CloseRestMenu();
        }

        // sleep_ui.c 0x57B7F0: every choice runs at least one hour. Morning and evening look at the hour
        // only, so asking for the morning at seven sleeps a whole day; "until healed" looks at the PC's
        // hit points only — not at fatigue, not at the followers.
        private bool RestGoesOn(Critter pc)
        {
            if (_restRemaining > 1)
            {
                _restRemaining--;
                return true;
            }

            int hour = _timeOfDay.Calendar.Hour;
            switch (_restRemaining)
            {
                case UntilMorning: return hour != MorningHour;
                case UntilEvening: return hour != EveningHour;
                case UntilHealed: return pc.Stats.HpDamage > 0;
                default: return false;
            }
        }

        // critter_resting_heal (0x45E910): the heal rate in hit points and three times that in fatigue,
        // times the bed's multiplier.
        private static void RestingHeal(Critter critter, int multiplier)
        {
            if (critter == null) return;
            int rate = DerivedStats.HealRate(critter) * multiplier;
            if (critter.Stats.HpDamage > 0) critter.Stats.HpDamage = Mathf.Max(0, critter.Stats.HpDamage - rate);
            if (critter.Stats.FatigueDamage > 0) critter.Stats.FatigueDamage = Mathf.Max(0, critter.Stats.FatigueDamage - 3 * rate);
        }

        /// <summary>Closes the menu; if the party was asleep it wakes (the light comes back).</summary>
        public void CloseRestMenu()
        {
            if (_isResting) UI.ScreenFader.Instance.FadeIn(FadeSeconds);
            if (_restBed) LeaveBed(_playerObject, _restBed);
            _restBed = null;
            _isResting = false;
            _isRestMenuOpen = false;
            _isWaitMenu = false;
        }

        // critter_enter_bed (critter.c:1876, retail 0x45F2D0): refused when somebody is in it; the
        // sleeper is marked asleep and not drawn, and the bed shows its next frame (the two-frame beds
        // have an occupied picture; the others do not change).
        // A critter standing on the bed's own tile — an NPC put there by the load-time pass — is moved
        // one tile aside, in direction 4 = (x+1, y+1), whatever stands there.
        private bool EnterBed(WorldObject critter, WorldObject bed)
        {
            if (!critter || !bed || bed.WhosInMe) return false;
            critter.CritterFlags |= OcfSleeping;
            bed.WhosInMe = critter;
            bed.WhosInMeOid = critter.Oid;
            StepArtFrame(bed, 1);
            SetDontDraw(critter, true);
            if (critter != _playerObject && LiveTileOf(critter) == LiveTileOf(bed))
            {
                Vector2Int aside = LiveTileOf(bed) + Vector2Int.one;
                critter.transform.position = IsoProjection.TileToWorld(aside.x, aside.y, PixelsPerUnit);
                critter.Tile = aside;
            }

            return true;
        }

        // critter_leave_bed (critter.c:1916, retail 0x45F3A0): nothing unless it is this critter's bed.
        private void LeaveBed(WorldObject critter, WorldObject bed)
        {
            if (!critter || !bed || bed.WhosInMe != critter) return;
            SetDontDraw(critter, false);
            critter.CritterFlags &= ~OcfSleeping;
            if (critter.Type == ObjectType.Npc) critter.NpcFlags &= ~WorldObject.OnfWaypointsBed;
            bed.WhosInMe = null;
            bed.WhosInMeOid = null;
            StepArtFrame(bed, -1);
        }

        private static void SetDontDraw(WorldObject obj, bool hidden)
        {
            if (hidden) obj.ObjectFlags |= OfDontDraw;
            else obj.ObjectFlags &= ~OfDontDraw;
            if (obj.View) obj.View.enabled = !obj.Off && !hidden;
        }

        // object_inc_current_aid / object_dec_current_aid: one frame on, back to the first after the
        // last; one frame back, never below the first.
        private void StepArtFrame(WorldObject obj, int by)
        {
            int frame = (int)((obj.ArtId >> ArtFrameShift) & ArtFrameMask);
            int count = _art != null ? _art.FrameCount(ResolveObjectArt(obj.ArtId)) : 0;
            int next = by > 0 ? (frame + 1 >= count ? 0 : frame + 1) : Mathf.Max(0, frame - 1);
            if (next == frame) return;
            obj.SetArt((obj.ArtId & ~((uint)ArtFrameMask << ArtFrameShift)) | ((uint)next << ArtFrameShift));
        }
    }
}
