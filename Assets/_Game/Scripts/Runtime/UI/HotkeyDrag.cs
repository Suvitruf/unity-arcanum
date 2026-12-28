namespace Arcanum.Runtime.UI
{
    /// <summary>What is under way to the hotkey bar (stru_683950, hotkey_ui.c:700). Lives as long as a session.</summary>
    public sealed class HotkeyDrag
    {
        internal HotkeyDragSource Carrier;

        /// <summary>For the pointer that shows it. The pointer says whether the button is still held: a source that is hidden
        /// meanwhile is not told that its drag is over.</summary>
        public HotkeyCargo Carried(bool isHeld)
        {
            if (Carrier && !isHeld) Carrier.LetGo();
            return Carrier ? Carrier.Cargo : default;
        }
    }
}
