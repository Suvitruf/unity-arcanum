namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// Post-dialog service directive set by an order effect or the <c>l:</c> option (engine <c>DialogState.field_17E8</c> — the
    /// dialog engine never opens UIs itself; <c>dialog_ui_process_option</c> reads this after the dialog
    /// closes and opens the matching screen). Values match the engine's.
    /// </summary>
    public enum DialogPostAction
    {
        None = 0,
        Barter = 3,         // `b:` option — inven_ui_open(pc, npc, BARTER); opening it ends the conversation
        CharacterSheet = 5, // `ce` — charedit_open(npc, CHAREDIT_MODE_PASSIVE): the follower's sheet
        WorldMap = 6,       // `l:` option — wmap_ui_open()
        Schematics = 7,     // `su` — schematic_ui_toggle(npc, pc)
        IdentifyItems = 8,  // `ii` — inventory UI in NPC-identify mode (flat 100-gold identify service)
        RepairItems = 9,    // `ri` — inventory UI in NPC-repair mode
    }

    /// <summary>
    /// What an option's effect string directed the conversation to do beyond mutating game state — the
    /// engine communicates these through <c>DialogState</c> fields (<c>field_17E8</c>/<c>field_17EC</c>,
    /// <c>reply</c>, the rebuilt options array); we return them explicitly.
    /// </summary>
    public sealed class DialogEffectResult
    {
        /// <summary>An <c>fl</c> final say: the NPC delivers this line, then the dialog ends (engine
        /// end-reason 4). −1 = none.</summary>
        public int FinalSayLine = -1;

        /// <summary>A mid-dialog redirect (<c>uw</c>/<c>et</c> success — engine <c>field_17EC</c> +
        /// redisplay): the conversation continues at this line. −1 = none.</summary>
        public int ContinueAtLine = -1;

        /// <summary>A generated NPC reply replacing the current node's speech (an <c>et</c> refusal, or the
        /// "as you wish" acknowledging a service order). Null = none.</summary>
        public SpokenLine NpcReply;

        /// <summary>With a refusal <see cref="NpcReply"/>: the text of the single generated PC option shown
        /// under it (gd 600–699); it leads to the refused option's authored target (engine copies
        /// <c>field_17F0[picked]</c> onto the rebuilt option 0).</summary>
        public string ReturnOptionText;

        /// <summary>A service order (<c>ce</c>/<c>su</c>/<c>ii</c>/<c>ri</c>): the dialog ends (no script
        /// hand-off) and the host opens the matching UI.</summary>
        public DialogPostAction PostAction;

        /// <summary>The string held a <c>co</c> and ran to its end: the attack has been made (the engine
        /// only notes the code and calls <c>ai_attack</c> after the last one, retail 0x4166FB).</summary>
        public bool Attack;
    }
}
