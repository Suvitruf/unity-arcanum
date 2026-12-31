using System.Collections.Generic;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Speaking to a creature (the talk goal's end, tb_ui.c <c>sub_57CC70</c>, retail 0x57CC70) and the
    /// line it answers with when no conversation comes of it (dialog_ui.c <c>sub_5681C0</c> → dialog.c
    /// <c>sub_4132A0</c>).
    /// <para>Every NPC that lives can be spoken to. Its dialog script is run at line 0; a script that
    /// opens a conversation ends by skipping the default. When the default is left to run — no script in
    /// the slot, a script that chose to do nothing, a dead or a surrendered NPC whose script is not
    /// flagged for that — the NPC runs from the one it surrendered to, or says its generic greeting:
    /// the same generated line a conversation's <c>g:</c> greeting is made of, floated over its head.</para>
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        private const uint ScriptDeathSpeech = 0x8;       // SF_DEATH_SPEECH
        private const uint ScriptSurrenderSpeech = 0x10;  // SF_SURRENDER_SPEECH
        private const int MindControlDialogScript = 2188; // script.c:334

        // One line over a speaker's head at a time (tb_remove before tb_add, dialog_ui.c:441).
        private readonly Dictionary<WorldObject, UI.FloatingText> _spokenLines = new Dictionary<WorldObject, UI.FloatingText>();

        /// <summary>Whether the talk goal begins, or goes on, for this creature (<c>sub_42ACD0</c>,
        /// anim.c:7895): it is there, and neither of the two is stoned, paralysed or stunned.</summary>
        public bool TalkGoalAllows(WorldObject npc)
        {
            if (!npc || npc.Off || (npc.ObjectFlags & 1u) != 0 || !_playerObject) return false;
            return !CannotTakePart(_playerObject) && !CannotTakePart(npc);

            static bool CannotTakePart(WorldObject critter)
                => (critter.SpellFlags & OsfStoned) != 0 || (critter.CritterFlags & (OcfParalyzed | OcfStunned)) != 0;
        }

        /// <summary>The player speaks to an NPC (<c>sub_57CC70</c>): its <c>SAP_DIALOG</c> script at line
        /// 0, and — when that leaves the default to run — flight from the party it surrendered to, or
        /// the generic greeting.</summary>
        public void StartDialog(WorldObject npc)
        {
            if (!npc || !_playerObject) return;
            BeginNpcAction(npc);
            if (!RunDialogScript(npc, 0)) return;
            if (!npc) return;

            // ai_surrendered + critter_party_same: the one it gave up to is of the speaker's party.
            WorldObject danger = npc.HasSurrendered ? FindSpellObject(npc.FleeingFromOid) : null;
            if (danger && (danger == _playerObject || FollowerRules.PcLeader(danger, FindNpcLeader) == _playerObject))
            {
                FleeFrom(npc, _playerObject);
                return;
            }

            SayGreeting(npc);
        }

        // script_execute's own rules for a dialog script on an NPC (script.c:322, retail 0x444A82): the
        // dead and the surrendered are left to the default unless the script is flagged to speak for
        // them, and a mind-controlled NPC answers with the mind-control script in place of its own.
        // Returns false when the script itself is to run.
        private bool DialogScriptStandsAside(ScriptFile file, WorldObject npc, ref ScriptFile run, ref int scriptNum)
        {
            if (npc.IsDead && (file.Flags & ScriptDeathSpeech) == 0) return true;
            if (npc.HasSurrendered && (file.Flags & ScriptSurrenderSpeech) == 0) return true;
            if ((npc.SpellFlags & FollowerRules.MindControlled) == 0) return false;
            run = _scriptDb?.Get(MindControlDialogScript);
            scriptNum = MindControlDialogScript;
            return false;
        }

        // ai_flee (ai.c:3953): the danger source becomes the speaker, and the NPC runs.
        private void FleeFrom(WorldObject npc, WorldObject danger)
        {
            if (NpcCombatant.TryGet(npc, out NpcCombatant brain)) brain.Flee(danger);
            else MakeFlee(npc, danger);
        }

        /// <summary>The generic greeting (<c>sub_4132A0</c>, retail 0x4132A0): empty when the NPC cannot
        /// speak (<c>ai_can_speak</c>, busy checks included). A follower of the speaker leaves out the
        /// remarks on company, spells and dress.</summary>
        public string GenericGreeting(WorldObject npc)
        {
            if (!npc || !_playerObject || AiCanSpeak(npc, false) != SpeakOk) return "";
            if (!(_localPlayer?.Character is PlayerCharacter pc) || !(npc.EnsureCritter() is NpcCharacter speaker)) return "";
            var context = new DialogContextAdapter(pc, speaker, _gameState, this);
            bool followsSpeaker = FollowerRules.PcLeader(npc, FindNpcLeader) == _playerObject;
            return DialogConversation.GenericGreeting(context, followsSpeaker);
        }

        // sub_5681C0 (dialog_ui.c:380) → dialog_ui_npc_say: the NPC turns to the speaker unless it is dead
        // or has something under way, and the line replaces whatever was over its head. No speech is
        // played for a generic greeting (the speech id passed is -1).
        private void SayGreeting(WorldObject npc)
        {
            string text = GenericGreeting(npc);
            TurnToPlayer(npc);
            SayOverHead(npc, text, Color.white);
            LastGreeting = text;
        }

        // A creature turns to a tile (anim_goal_rotate, anim.c:13231): not one that lies senseless, that waits for its turn
        // or that has something under way (sub_423300).
        private void TurnTo(WorldObject npc, Vector2Int tile)
        {
            if (!npc || HasGoalUnderWay(npc)) return;
            Critter critter = npc.EnsureCritter();
            if (!CombatStats.IsActive(critter) || !Combat.IsTurn(critter)) return;
            Vector2Int delta = tile - LiveTileOf(npc);
            if (delta != Vector2Int.zero) SetRotation(npc, IsoProjection.LocationRot(delta.x, delta.y));
        }

        /// <summary>The last generic greeting an NPC gave ("" when it had nothing to say) — for the
        /// developer's probe.</summary>
        public string LastGreeting { get; internal set; }

        /// <summary>For the developer's probe: an NPC as the talk goal sees it.</summary>
        public string DescribeGreeting(WorldObject npc)
        {
            Vector2Int delta = PlayerTile - npc.Tile;
            int distance = Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y));
            bool faces = delta != Vector2Int.zero
                && Formats.Art.CritterArtResolver.RotationOf(npc.ArtId) == IsoProjection.LocationRot(delta.x, delta.y);
            _spokenLines.TryGetValue(npc, out UI.FloatingText line);
            return $"dialognum={npc.DialogNum} distance={distance} talkable={Interaction.CanTalk(npc) && TalkGoalAllows(npc)}"
                + $" conversation={_dialogWith == npc} facesplayer={faces} said={(LastGreeting == null ? "nothing" : "line")}"
                + $" overhead={(line ? "line" : "nothing")} greeting='{LastGreeting}'";
        }

        // sub_423300: a goal that is not a background one is running for the creature.
        private static bool HasGoalUnderWay(WorldObject npc)
        {
            if (NpcCombatant.TryGet(npc, out NpcCombatant brain) && brain.isActiveAndEnabled) return true;
            if (npc.TryGetComponent(out ScriptedMoveController walk) && walk.IsMoving) return true;
            if (npc.TryGetComponent(out FollowerController follower) && follower.IsMoving) return true;
            return npc.TryGetComponent(out SpriteFrameAnimator animator) && animator.IsPlayingOnce;
        }

        /// <summary>The NPC that says a line of the conversation turns to the player, unless it is dead
        /// or has something under way (<c>dialog_ui_npc_say</c>, retail 0x568617).</summary>
        public void TurnToPlayer(WorldObject npc)
        {
            if (_playerObject) TurnTo(npc, PlayerTile);
        }

        /// <summary>The player turns to the one it answers (<c>dialog_ui_pc_say</c>, retail 0x5686C0).</summary>
        public void TurnPlayerTo(WorldObject npc)
        {
            if (npc && _playerCtrl) _playerCtrl.FaceTile(npc.Tile);
        }

        /// <summary>A line an NPC is left saying when its conversation is over — the parting line of
        /// end reason 4, or the line that was up when the talk was cut short from outside
        /// (<c>dialog_ui_npc_say</c> / <c>tb_expire_in(npc, TB_EXPIRE_DEFAULT)</c>, dialog_ui.c:239, 318).</summary>
        public void FloatSpokenLine(WorldObject speaker, string text)
        {
            if (speaker) SayOverHead(speaker, text, Color.white);
        }

        /// <summary>A line is said aloud, if it has a recording (<c>dialog_ui_speech_start</c>, retail
        /// 0x5688D0). The recording is chosen by the one it is said to.</summary>
        private void Speak(SpokenLine line, WorldObject listener)
        {
            if (line == null || line.Speech.IsNone) return;
            _events?.Speech.RaiseSpoken(line.Speech, listener == _playerObject ? PcIsMaleForDialog : NpcIsMaleForDialog(listener));
        }

        private long _speechSequence;

        private void RemoveSpeech(WorldObject speaker)
        {
            if (speaker && _spokenLines.Remove(speaker, out UI.FloatingText line) && line) line.Dismiss();
        }

        private Material _speechLetters; // destroyed with the world

        private Material SpeechLetters()
        {
            if (!_speechLetters) _speechLetters = UI.FloatingText.CreateBubbleMaterial();
            return _speechLetters;
        }

        private void ClearSpeech()
        {
            foreach (UI.FloatingText line in new List<UI.FloatingText>(_spokenLines.Values))
            {
                if (line) line.Dismiss();
            }
            _spokenLines.Clear();
        }

        // tb_remove + tb_add. The eight slots include the permanent conversation line.
        // Reads the lines of the street and draws one of them behind the loading screen. The first cry of a
        // paperboy would otherwise do it in the middle of a walk (7-9 ms of one frame).
        private void WarmSpeech()
        {
            if (!_playerObject || !_hud || _gameState == null) return;
            string text = NewspaperHeadline(_gameState.Newspapers.Current);
            bool listenerIsMale = NpcIsMaleForDialog(_playerObject);
            GeneratedDialog lines = ((IDialogHost)this).GeneratedDialog;
            foreach (bool speakerIsMale in new[] { true, false })
                text += " " + lines.NpcGeneric(new DialogSpeakers(listenerIsMale, speakerIsMale), 4100, 4199);
            UI.FloatingText.SpawnBubble(_playerObject.transform, (RectTransform)_hud.transform, DialogText.ForDisplay(text), Color.white, false, SpeechLetters(), _hud.SpeechFont, _settings).Dismiss();
        }

        internal UI.FloatingText SayOverHead(WorldObject speaker, string text, Color color, bool permanent = false)
        {
            RemoveSpeech(speaker);
            if (!speaker || string.IsNullOrWhiteSpace(text) || !_hud) return null;
            if (_spokenLines.Count >= 8)
            {
                UI.FloatingText oldest = null;
                foreach (UI.FloatingText candidate in _spokenLines.Values)
                {
                    if (candidate && !candidate.Permanent && (!oldest || candidate.Sequence < oldest.Sequence)) oldest = candidate;
                }
                if (!oldest) return null;
                oldest.Dismiss();
            }

            var line = UI.FloatingText.SpawnBubble(speaker.transform, (RectTransform)_hud.transform, DialogText.ForDisplay(text), color, permanent, SpeechLetters(), _hud.SpeechFont, _settings);
            line.Sequence = ++_speechSequence;
            _spokenLines[speaker] = line;
            line.Destroyed += expired =>
            {
                if (_spokenLines.TryGetValue(speaker, out UI.FloatingText current) && ReferenceEquals(current, expired))
                    _spokenLines.Remove(speaker);
            };
            return line;
        }
    }
}
