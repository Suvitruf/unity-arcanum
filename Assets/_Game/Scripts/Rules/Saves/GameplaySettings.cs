using Newtonsoft.Json;

namespace Arcanum.Runtime.Saves
{
    /// <summary>
    /// Gameplay choices are stored in the save
    /// (<see cref="CharacterSaveData.Gameplay"/>), surfaced in the main menu's Options page — so the
    /// choice of "how to play" travels with the character, unlike client-side knobs (volume, keys)
    /// which stay in PlayerPrefs.
    /// </summary>
    public sealed class GameplaySettings
    {
        /// <summary>Scripted damage (traps, scripted events) credits the kill — XP + logbook — to the
        /// character who set the script off. Retail (off): scripted damage is anonymous and pays nothing
        /// (script.c builds its combat context with a NULL attacker).</summary>
        [JsonProperty] public bool CreditScriptedKills;

        /// <summary>The world map gets the "Message Quill": the player writes notes on it (three marker
        /// kinds, 49 characters). Retail (off): the note editor exists in the executable but nothing ever
        /// starts it — the feature was cut. Notes written while it was on stay in the save and are simply
        /// not shown.</summary>
        [JsonProperty] public bool PlayerMapNotes;

        /// <summary>The mouse wheel zooms the world map (about a quarter of its size to three times).
        /// Retail (off): the world map is always one map pixel per screen pixel; the only wider look is
        /// the continent view.</summary>
        [JsonProperty] public bool WorldMapZoom;

        /// <summary>Widen the two map lenses and smooth the overland picture at scaled resolutions.</summary>
        [JsonProperty] public bool WideMapLens;

        /// <summary>Notices floating in the world: a quest's new state ("Quest Accepted"), the XP a quest
        /// pays, and "&lt;name&gt; joins you" when a follower is recruited. Retail (off): none of these
        /// exist — a quest change lights the logbook button and a finished quest plays its sound; a new
        /// follower's portrait simply appears.</summary>
        [JsonProperty] public bool QuestNotices;

        /// <summary>Show names over loose items and piles while Alt or the left trigger is held.</summary>
        [JsonProperty] public bool GroundItemLabels = true;

        /// <summary>The engine's "Combat Taunts" option (options_ui.mes 204; setting "combat taunts"): on a
        /// critical hit or a critical miss of the player, one of the followers may comment. On by
        /// default, as in retail (combat_init, 0x4B1E27 — arcanum-ce has it off).</summary>
        [JsonProperty] public bool CombatTaunts = true;

        /// <summary>Show health bars, initiative and extra controls above the classic combat display.</summary>
        [JsonProperty] public bool ExtraCombatHud;

        /// <summary>The engine's "Follower Skills" option (options_ui.mes 107; setting "follower skills",
        /// on by default — skill.c:353, retail 0x4C5BD7): when the player disarms a trap from the skill
        /// bar or uses a lockpick on something, the one of the party who is best at it does it. Holding
        /// Ctrl keeps the player as the one who acts.</summary>
        [JsonProperty] public bool FollowerSkills = true;

        /// <summary>Repeat the player's attack in real time (combat_auto_attack_get). The engine's own
        /// option, on by default in retail (combat_init, 0x4B1E0B registers it with "1" — arcanum-ce has
        /// "0"). A profile saved before 2026-12-02 keeps the value it stored.</summary>
        [JsonProperty] public bool AutoAttack = true;

        /// <summary>Run by default (get_always_run). Control reverses the selection.</summary>
        [JsonProperty] public bool AlwaysRun;

        public GameplaySettings Clone() => (GameplaySettings)MemberwiseClone();
    }
}
