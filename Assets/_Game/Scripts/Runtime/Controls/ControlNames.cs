using System.Text;
using UnityEngine;

namespace Arcanum.Runtime.Controls
{
    /// <summary>
    /// What the Controls page of the Options shows: which actions it lists and in what order, what each
    /// is called, how a key is written, and which keys may be bound at all (documentation_unity/controls.md).
    /// </summary>
    public static class ControlNames
    {
        /// <summary>The actions on the page, in its order. <see cref="GameAction.Cancel"/> is left out:
        /// Esc backs out of everything — the page's own "press a key" included — and stays fixed.</summary>
        public static readonly GameAction[] Listed =
        {
            GameAction.OpenMap,
            GameAction.OpenLogbook,
            GameAction.OpenCrafting,
            GameAction.OpenSpellbook,
            GameAction.OpenCharSheet,
            GameAction.CombatMode,
            GameAction.ToggleCombatMode,
            GameAction.EndTurn,
            GameAction.RecenterCamera,
            GameAction.ZoomIn,
            GameAction.ZoomOut,
            GameAction.QuickSave,
            GameAction.QuickLoad,
            GameAction.Rest,
            GameAction.OpenSkills,
            GameAction.OpenFate,
            GameAction.OpenInventory,
            GameAction.OrderWalk,
            GameAction.OrderAttack,
            GameAction.OrderStayClose,
            GameAction.OrderSpreadOut,
            GameAction.OrderBackOff,
            GameAction.OrderFollow,
            GameAction.ToggleWalkability,
            GameAction.ToggleQuestDebug,
            GameAction.ToggleRenderStats,
            GameAction.ToggleFrameRate,
            GameAction.SceneryDiagnostics,
        };

        public static string ActionName(GameAction action)
        {
            switch (action)
            {
                case GameAction.Cancel: return "Cancel / menu";
                case GameAction.OpenMap: return "Map";
                case GameAction.OpenLogbook: return "Logbook";
                case GameAction.OpenCrafting: return "Schematics";
                case GameAction.OpenSpellbook: return "Spells";
                case GameAction.OpenCharSheet: return "Character";
                case GameAction.CombatMode: return "Combat mode";
                case GameAction.ToggleCombatMode: return "Turn-based mode";
                case GameAction.EndTurn: return "End turn";
                case GameAction.RecenterCamera: return "Centre on party";
                case GameAction.ZoomIn: return "Zoom in";
                case GameAction.ZoomOut: return "Zoom out";
                case GameAction.QuickSave: return "Quick save";
                case GameAction.QuickLoad: return "Quick load";
                case GameAction.Rest: return "Sleep / wait";
                case GameAction.OpenSkills: return "Skills";
                case GameAction.OpenFate: return "Fate points";
                case GameAction.OpenInventory: return "Inventory";
                case GameAction.OrderWalk: return "Followers: walk there";
                case GameAction.OrderAttack: return "Followers: attack";
                case GameAction.OrderStayClose: return "Followers: stay close";
                case GameAction.OrderSpreadOut: return "Followers: spread out";
                case GameAction.OrderBackOff: return "Followers: back off";
                case GameAction.OrderFollow: return "Followers: follow (says the word)";
                case GameAction.ToggleWalkability: return "Debug: walkability";
                case GameAction.ToggleQuestDebug: return "Debug: quests";
                case GameAction.ToggleRenderStats: return "Debug: render stats";
                case GameAction.ToggleFrameRate: return "Debug: frame rate";
                case GameAction.SceneryDiagnostics: return "Debug: scenery";
                default: return Spaced(action.ToString());
            }
        }

        /// <summary>Whether a key can be given to an action: a key of the keyboard other than Esc (mouse
        /// and joystick buttons are not handled by the map).</summary>
        public static bool IsBindable(KeyCode key) => key != KeyCode.Escape && KeyCodeMap.IsMapped(key);

        /// <summary>How an action's binding is written: its key, with "Shift+" for a Shift chord.</summary>
        public static string BindingName(InputMap map, GameAction action)
            => (InputMap.NeedsShift(action) ? "Shift+" : "") + KeyName(map.BindingOf(action));

        public static string KeyName(KeyCode key)
        {
            if (key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9) return ((int)(key - KeyCode.Alpha0)).ToString();
            if (key >= KeyCode.Keypad0 && key <= KeyCode.Keypad9) return "Num " + (int)(key - KeyCode.Keypad0);
            switch (key)
            {
                case KeyCode.None: return "-";
                case KeyCode.Return: return "Enter";
                case KeyCode.Escape: return "Esc";
                case KeyCode.BackQuote: return "` / ~"; // a lone backquote is all but invisible
                case KeyCode.Minus: return "-";
                case KeyCode.Equals: return "=";
                case KeyCode.LeftBracket: return "[";
                case KeyCode.RightBracket: return "]";
                case KeyCode.Semicolon: return ";";
                case KeyCode.Quote: return "'";
                case KeyCode.Comma: return ",";
                case KeyCode.Period: return ".";
                case KeyCode.Slash: return "/";
                case KeyCode.Backslash: return "\\";
                case KeyCode.KeypadEnter: return "Num Enter";
                case KeyCode.KeypadPlus: return "Num +";
                case KeyCode.KeypadMinus: return "Num -";
                case KeyCode.KeypadMultiply: return "Num *";
                case KeyCode.KeypadDivide: return "Num /";
                case KeyCode.KeypadPeriod: return "Num .";
                case KeyCode.KeypadEquals: return "Num =";
                default: return Spaced(key.ToString());
            }
        }

        // "PageUp" → "Page Up"; names of one word or with digits ("F12") come through as they are.
        private static string Spaced(string name)
        {
            var sb = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsUpper(name[i]) && char.IsLower(name[i - 1])) sb.Append(' ');
                sb.Append(name[i]);
            }
            return sb.ToString();
        }
    }
}
