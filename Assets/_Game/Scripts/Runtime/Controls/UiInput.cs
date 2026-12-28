using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

namespace Arcanum.Runtime.Controls
{
    /// <summary>
    /// How the interface (UGUI) hears the devices. The scene's event system uses the Input System's UI
    /// module; this sets the two things about it that the game decides, on every scene that has one (<see cref="GameApplication"/>):
    /// <list type="bullet">
    /// <item>Keys do not walk the interface. With a mouse nothing shows which button is "selected", and
    /// the module's Submit — Enter, the end-turn key — would press whichever button was clicked last.
    /// Navigation comes back with the controller, together with a focus the player can see.</item>
    /// <item>One notch of the wheel scrolls a list by exactly its
    /// <see cref="UnityEngine.UI.ScrollRect.scrollSensitivity"/> pixels (the module's default multiplies
    /// that by six).</item>
    /// </list>
    /// </summary>
    public static class UiInput
    {
        public static void Configure(EventSystem events)
        {
            if (!events) return;
            events.sendNavigationEvents = false;
            if (events.TryGetComponent(out InputSystemUIInputModule module)) module.scrollDeltaPerTick = 1f;
        }
    }
}
