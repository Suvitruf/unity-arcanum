using UnityEngine.EventSystems;

namespace Arcanum.Runtime.Controls
{
    /// <summary>
    /// Whether the pointer of <see cref="GameInput"/> is over the interface — the test that keeps a click
    /// on a HUD button from also walking the character there. Every pointer the game has is a device of
    /// Unity's Input System, which the UI event system follows by itself, so the event system knows.
    /// </summary>
    public static class PointerUi
    {
        public static bool IsOverUi(GameInput input)
        {
            EventSystem events = EventSystem.current;
            return events && input.PointerPresent && events.IsPointerOverGameObject();
        }
    }
}
