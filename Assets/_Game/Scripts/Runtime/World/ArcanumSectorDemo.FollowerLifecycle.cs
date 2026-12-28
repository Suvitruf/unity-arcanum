using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private readonly HashSet<WorldObject> _pendingFollowerBindings = new HashSet<WorldObject>();

        /// <summary>ai_check_follow, ai.c:3127. Dialog's force option skips only the preliminary
        /// capacity gate; script/spell force bypasses admission completely in FollowCritter.</summary>
        public FollowResult CheckFollowerAdmission(NpcCharacter npc, WorldObject leader, bool ignoreCharismaLimits = false)
        {
            WorldObject body = npc?.Body;
            if (!body || !leader) return FollowResult.NotAllowed;
            Critter candidate = leader.EnsureCritter();
            if (candidate == null) return FollowResult.NotAllowed;
            WorldObject controller = MindControllerOf(body);
            int reaction = ReputationRules.EffectiveReaction(npc, candidate as PlayerCharacter);
            return FollowerRules.CheckFollow(body, leader, FindNpcLeader(body), controller,
                FollowerRules.PcLeader(body, FindNpcLeader), AiParamsFor(body), reaction,
                StatLevels.Of(body, 19), StatLevels.Of(leader, 19), FollowerRules.CountFollowers(DirectFollowersOf(leader)), ignoreCharismaLimits);
        }

        private WorldObject MindControllerOf(WorldObject body)
        {
            if (!body || (body.SpellFlags & FollowerRules.MindControlled) == 0 || Casting.Maintenance == null) return null;
            foreach (MaintainedSpell run in Casting.Maintenance.Active)
                foreach (SpellFlagBinding binding in run.OwnedFlags)
                    if (binding.Target == body && binding.Field == "obj_f_spell_flags"
                        && (binding.Mask & FollowerRules.MindControlled) != 0) return run.Caster?.Body;
            return null;
        }

        private List<string> EnsureDirectFollowerList(WorldObject leader)
        {
            if (leader.FollowerOids != null) return leader.FollowerOids;
            var ordered = new List<string>();
            foreach (WorldObject follower in DirectFollowersOf(leader))
                if (!string.IsNullOrEmpty(follower.Oid) && !ordered.Contains(follower.Oid)) ordered.Add(follower.Oid);
            leader.FollowerOids = ordered;
            return ordered;
        }

        /// <summary>critter_follow (critter.c:875). Restoration only rebinds the saved relation;
        /// it never reruns admission, appends/reorders a saved list, or changes forced/wait flags.</summary>
        public bool FollowCritter(NpcCharacter npc, WorldObject leader, bool force, bool restoring = false)
        {
            WorldObject body = npc?.Body;
            if (!body || body.Type != ObjectType.Npc) return false;
            if (restoring)
            {
                if (string.IsNullOrEmpty(body.LeaderOid) && leader) body.LeaderOid = leader.Oid;
                _pendingFollowerBindings.Add(body);
                RebindFollowerController(body);
                return true;
            }
            if (!leader || leader == body || leader.EnsureCritter() == null) return false;
            var ancestors = new HashSet<WorldObject>();
            for (WorldObject ancestor = leader; ancestor && ancestors.Add(ancestor); ancestor = FindNpcLeader(ancestor))
                if (ancestor == body) return false;
            if (!force && CheckFollowerAdmission(npc, leader) != FollowResult.Ok) return false;

            // The relation is kept by object id on both sides. An object made at run time (a script's
            // SAT_CREATE_OBJECT, a summon) has none until something needs one; without it the leader's
            // list would hold an empty entry that resolves to nobody.
            SpellObjectIdentity(body);
            SpellObjectIdentity(leader);

            if (!string.IsNullOrEmpty(body.LeaderOid)) DetachLeader(body, FindNpcLeader(body));
            List<string> followers = EnsureDirectFollowerList(leader);
            followers.RemoveAll(oid => oid == body.Oid);
            followers.Add(body.Oid);
            body.LeaderOid = leader.Oid;
            body.NpcFlags &= ~(WorldObject.OnfJilted | WorldObject.OnfAiWaitHere);
            if (force) body.NpcFlags |= FollowerRules.ForcedFollower;
            body.WaitUntilMs = -1;
            if ((leader.SpellFlags & OsfTempusFugit) != 0) body.SpellFlags |= OsfTempusFugit;
            RebindFollowerController(body);
            foreach (WorldObject child in AllFollowersOf(body)) RebindFollowerController(child);
            // critter_follow (critter.c:918): the newcomer hides, or stops hiding, as its leader does.
            SetConcealed(body, Concealment.IsOn(leader));
            return true;
        }

        // critter_follow also disbands before attaching to a new leader. Keep the body in place
        // during the handover so that its own followers never see an intermediate party change.
        private void DetachLeader(WorldObject body, WorldObject leader)
        {
            if (leader) EnsureDirectFollowerList(leader).RemoveAll(oid => oid == body.Oid);
            // critter_disband_internal → sub_459EA0 (magictech.c:6914): the leader's Tempus Fugit no longer
            // covers the follower, and a familiar gives its master's familiar slot back.
            body.SpellFlags &= ~OsfTempusFugit;
            if (leader && (body.NpcFlags & FollowerRules.Familiar) != 0) leader.SpellFlags &= ~OsfFamiliar;
            body.LeaderOid = null;
            body.NpcFlags &= ~FollowerRules.ForcedFollower;
        }

        private bool DisbandCritter(WorldObject body, bool force)
        {
            if (!body || body.Type != ObjectType.Npc) return false;
            WorldObject leader = FindNpcLeader(body);
            if (!leader && string.IsNullOrEmpty(body.LeaderOid)) return true;
            if (!force && leader && (leader.EnsureCritter()?.Stats.Effective(Stat.Charisma) >= 20 || MindControllerOf(body))) return false;
            DetachLeader(body, leader);
            body.NpcFlags &= ~WorldObject.OnfAiWaitHere;
            body.WaitUntilMs = -1;
            if (Concealment.IsOn(body)) SetConcealed(body, false); // critter_disband also reveals the departing branch
            _pendingFollowerBindings.Remove(body);
            SetFollowerPartyMembership(body, false);
            FollowerController controller = body.GetComponent<FollowerController>();
            if (controller) controller.enabled = false;
            // critter_disband (0x45DFC0) leaves a fight alone: whoever fights goes on with it, no longer for the party.
            if (body.Critter != null && !AiKos.IsAtOdds(body)) Combat?.Leave(body.Critter);
            foreach (WorldObject child in AllFollowersOf(body)) RebindFollowerController(child);
            return true;
        }

        // Called only after destruction was accepted. Waiting NPCs keep the immediate leader ID
        // without being in the active array. Their own followers continue to follow them.
        private void ReleaseDestroyedLeader(WorldObject leader)
        {
            if (!leader || leader.Type != ObjectType.Npc || string.IsNullOrEmpty(leader.Oid)) return;
            List<WorldObject> children = null;
            foreach (WorldObject body in FollowerWorldObjects())
                if (body != leader && body.Type == ObjectType.Npc && body.LeaderOid == leader.Oid)
                    (children ??= new List<WorldObject>()).Add(body);
            if (children != null)
                foreach (WorldObject child in children)
                    if (child && child.LeaderOid == leader.Oid) DisbandCritter(child, force: true);
            leader.FollowerOids?.Clear();
            // A summon has no authored placement to suppress. Only an existing world record or a
            // follower on an unloaded map can still need its identity after the spell ends.
            if (leader.IsSummoned && !NeedsSummonRemovalRecord(leader.Oid)) return;
            _worldActors[leader.Oid] = new Saves.WorldActorRecord { Oid = leader.Oid, Removed = true, Destroyed = true };
        }

        private bool NeedsSummonRemovalRecord(string oid)
        {
            if (_worldActors.ContainsKey(oid)) return true;
            foreach (var record in _worldActors.Values)
                if (record.Actor?.LeaderOid == oid) return true;
            return _worldDeltas.HasFollowerOf(oid);
        }

        private const uint OsfTempusFugit = 0x04000000; // OSF_TEMPUS_FUGIT
        private const uint OsfFamiliar = 0x40000000;    // OSF_FAMILIAR

        /// <summary>stat.c:739 — a PC whose alignment changed asks each direct follower to look at its
        /// leader again, and tells it which way the leader moved. Waiting followers are not in the
        /// list and are not asked.</summary>
        private void OnPlayerAlignmentChanged(int old, int current)
        {
            if (!_playerObject) return;
            foreach (WorldObject follower in DirectFollowersOf(_playerObject))
            {
                if (!follower || follower.Type != ObjectType.Npc) continue;
                follower.NpcFlags |= WorldObject.OnfCheckLeader;
                follower.CritterFlags2 |= current >= old ? WorldObject.Ocf2CheckAlignGood : WorldObject.Ocf2CheckAlignBad;
            }
        }

        /// <summary>The loyalty half of a follower's idle AI tick (ai.c:2415-2445, retail 0x4AC380), run
        /// while the follower stands in range of its leader with nothing to do.
        /// <para>First the admission check again, without the follower limit (<c>ai_check_follow</c>): a
        /// follower that would no longer join leaves — <c>critter_disband</c>, which an extraordinary
        /// leader or a maintained mind control refuses — is marked jilted and says why with the
        /// won't-follow line. Otherwise, if it was asked to look at its leader again
        /// (<c>ONF_CHECK_LEADER</c>, as the tick found it), it runs <c>ai_check_leader</c> and voices
        /// a warning when the leader is close to the limit.</para>
        /// <para>arcanum-ce has the leaving follower speak the warning line; retail calls the
        /// won't-follow function there (0x4AC49B → 0x413A90).</para></summary>
        internal void CheckFollowerLoyalty(WorldObject body)
        {
            if (!body || body.Type != ObjectType.Npc || (body.NpcFlags & WorldObject.OnfAiWaitHere) != 0) return;
            WorldObject leader = FindNpcLeader(body);
            if (!leader || !(body.EnsureCritter() is NpcCharacter npc)) return;
            bool lookAgain = (body.NpcFlags & WorldObject.OnfCheckLeader) != 0;

            if (LeavesLeader(npc, leader) || !lookAgain) return;
            body.NpcFlags &= ~WorldObject.OnfCheckLeader;
            int reaction = ReputationRules.EffectiveReaction(npc, leader.EnsureCritter() as PlayerCharacter);
            FollowResult warning = FollowerRules.CheckLeader(body, leader, MindControllerOf(body),
                FollowerRules.PcLeader(body, FindNpcLeader), AiParamsFor(body), reaction, StatLevels.Of(body, 19), StatLevels.Of(leader, 19));
            FloatFollowerLine(body, FollowerRules.WarningLineRange(warning), listener: leader);
        }

        private bool LeavesLeader(NpcCharacter npc, WorldObject leader)
        {
            WorldObject body = npc.Body;
            FollowResult refusal = CheckFollowerAdmission(npc, leader, ignoreCharismaLimits: true);
            if (refusal == FollowResult.Ok || !DisbandCritter(body, force: false)) return false;
            body.NpcFlags |= WorldObject.OnfJilted;
            FloatFollowerLine(body, FollowerRules.WontFollowLineRange(refusal), listener: leader);
            return true;
        }

        // ai_attack (0x4A9963). Even a stray hit prompts an immediate admission check.
        internal void HitByLeader(WorldObject body, WorldObject leader, bool accidental)
        {
            if (!(body.EnsureCritter() is NpcCharacter npc)) return;
            if (!accidental) AdjustReaction(body, leader, AiParamsFor(body).Values[9]);
            if (!LeavesLeader(npc, leader) && RandomBetween(1, 3) == 1)
                FloatFollowerLine(body, 2300, listener: leader);
        }

        // ai_float_line_func with a generated line: only a follower that is active (critter_is_active) and
        // able to speak says anything; its own override dialog is tried before the shared tables. The
        // line is addressed to the listener the engine's caller names — the leader for an answer, an
        // objection, a warning or a parting word; whoever is fled from for the cry of flight — and goes
        // up as every spoken line does (dialog_ui_npc_say): the speaker turns to the player it addresses,
        // and the line takes the place of the one over its head.
        private void FloatFollowerLine(WorldObject actor, int range, bool mustBeActive = true, WorldObject listener = null)
        {
            bool checkBusy = range == LetMeHandleRange || range == 1900 || range == 2000 || range == 2200;
            if (range == 0 || !actor || AiCanSpeak(actor, !checkBusy) != SpeakOk) return;
            if (mustBeActive && !CombatStats.CanAct(actor.EnsureCritter())) return;
            if (!listener) listener = FollowerRules.PcLeader(actor, FindNpcLeader);
            if (!listener) listener = _playerObject;
            Formats.Dialog.SpokenLine line = BarkLine(actor, listener, range, range + 99);
            if (string.IsNullOrEmpty(line?.Text)) return;
            if (listener == _playerObject) TurnToPlayer(actor);
            SayOverHead(actor, line.Text, UnityEngine.Color.white);
            Speak(line, listener);
        }

        private void SetFollowerPartyMembership(WorldObject body, bool member)
        {
            bool wasMember = body.IsFollower;
            body.IsFollower = member;
            Critter critter = body.EnsureCritter();
            if (member)
            {
                // Keep the source suppressed if the party now owns the only live copy.
                if (!string.IsNullOrEmpty(body.Oid) && _worldActors.TryGetValue(body.Oid, out var saved) && !saved.Removed)
                    _worldActors[body.Oid] = new Saves.WorldActorRecord { Oid = body.Oid, Removed = true };
                if (_party != null && !_party.Contains(critter)) _party.Add(critter);
                if (body.transform.parent != transform) DetachFromSector(body);
            }
            else
            {
                _party?.Remove(critter);
                if (wasMember) ReturnNpcToSector(body);
            }
        }

        private bool IsActiveFollowerOfPlayer(WorldObject body)
        {
            var seen = new HashSet<WorldObject>();
            while (body && seen.Add(body))
            {
                if (body == _playerObject) return true;
                if (body.Type != ObjectType.Npc || (body.NpcFlags & WorldObject.OnfAiWaitHere) != 0) return false;
                WorldObject leader = FindNpcLeader(body);
                if (!leader || (leader.FollowerOids != null && !leader.FollowerOids.Contains(body.Oid))) return false;
                body = leader;
            }
            return false;
        }

        private void RebindFollowerController(WorldObject body)
        {
            if (!body || body.Type != ObjectType.Npc) return;
            WorldObject leader = FindNpcLeader(body);
            FollowerController controller = body.GetComponent<FollowerController>();
            if (!leader && body.IsFollower && !_playerObject)
            {
                _pendingFollowerBindings.Add(body);
                return; // initial ring loads before the legacy PC identity/party exists
            }
            if (!leader && !string.IsNullOrEmpty(body.LeaderOid))
            {
                if (_worldActors.TryGetValue(body.LeaderOid, out var saved) && saved.Destroyed)
                {
                    DisbandCritter(body, force: true);
                    return;
                }
                _pendingFollowerBindings.Add(body);
                if (body.IsFollower) SetFollowerPartyMembership(body, true);
                if (controller) controller.enabled = false;
                return; // referenced leader's sector/body has not materialized; retain saved identity and membership
            }
            _pendingFollowerBindings.Remove(body);
            bool active = leader && (body.NpcFlags & WorldObject.OnfAiWaitHere) == 0
                && (leader.FollowerOids == null || leader.FollowerOids.Contains(body.Oid));
            SetFollowerPartyMembership(body, active && IsActiveFollowerOfPlayer(body));
            if (!active || body.IsDead)
            {
                if (controller) controller.enabled = false;
                return;
            }
            if (!controller)
            {
                controller = body.gameObject.AddComponent<FollowerController>();
                controller.Init(this, body, PixelsPerUnit, leader);
            }
            else if (!controller.enabled || controller.Leader != leader) controller.SetLeader(leader);
            controller.enabled = true;
            if (!controller.OwnsCombatGoal && NpcCombatant.TryGet(body, out NpcCombatant combatant)) combatant.enabled = false;
            _sim?.Register(body.Critter);
        }

        /// <summary>Re-resolve ownership after sector/party/spell materialization. Saved OIDs remain
        /// intact while their immediate leader is unavailable; resolution never recruits them to the PC.</summary>
        private void RebindFollowerControllers()
        {
            if (!_playerObject) return;
            var candidates = new HashSet<WorldObject>(_pendingFollowerBindings);
            foreach (WorldObject body in FollowerWorldObjects())
                if (body.Type == ObjectType.Npc && (!string.IsNullOrEmpty(body.LeaderOid) || body.IsFollower)) candidates.Add(body);
            foreach (WorldObject body in candidates) if (body) RebindFollowerController(body);
            _pendingFollowerBindings.RemoveWhere(body => !body);
        }

        private void RetryPendingFollowerBindings()
        {
            foreach (WorldObject body in new List<WorldObject>(_pendingFollowerBindings))
            {
                if (!body) continue;
                try
                {
                    RebindFollowerController(body);
                }
                catch (System.Exception e)
                {
                    ReportFault("The leader", body, e);
                }
            }
            _pendingFollowerBindings.RemoveWhere(body => !body);
        }
    }
}
