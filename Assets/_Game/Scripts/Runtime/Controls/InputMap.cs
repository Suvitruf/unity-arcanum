using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime.Controls
{
    /// <summary>The remappable game actions (documentation_unity/controls.md). Debug toggles live here too so they are
    /// rebindable away from clashes, but they poll through <see cref="InputMap.DownGlobal"/> (context-free).</summary>
    public enum GameAction
    {
        Cancel,             // ESC — close the top modal / open the in-play menu
        OpenMap,            // M
        OpenLogbook,        // J
        OpenCrafting,       // T
        OpenSpellbook,      // V
        OpenCharSheet,      // C
        QuickSave,          // F7 — the engine's quick save key
        RecenterCamera,     // Space
        ToggleCombatMode,   // Tab — real time ↔ turn-based (the engine's Space)
        EndTurn,            // Return (alt: keypad enter)
        ToggleWalkability,  // Shift+1 (debug)
        ToggleQuestDebug,   // Shift+2 (debug)
        ToggleRenderStats,  // Shift+3 (debug)
        ToggleFrameRate,    // Shift+4 (debug)
        SceneryDiagnostics, // Shift+6 (debug)
        CombatMode,         // R — the player's combat mode (engine intgame_combat_mode_toggle)
        QuickLoad,          // F9 — back to the last save
        Rest,               // S — the engine's sleep / wait menu (ui_sleep_toggle)
        OpenSkills,         // K — the skill bar (intgame.c:2497)
        OpenFate,           // F — the fate window (retail key switch 0x54C649)
        OrderWalk,          // F1 — the engine's group orders to every follower in earshot (intgame.c:2810,
        OrderAttack,        // F2    broadcast.mes 500–505): walk to the tile under the cursor, attack the
        OrderStayClose,     // F3    thing under it, stay close, spread out, back off; and F6 "Follow",
        OrderSpreadOut,     // F4    which in retail only makes the PC say the word (its text has no '#',
        OrderBackOff,       // F5    and the fallback goal is refused for a PC)
        OrderFollow,        // F6
        OpenInventory,      // I — the inventory, and shut again (intgame.c:2531, retail 0x54C68C)
        ZoomIn,             // = (keypad + too) — one whole zoom level closer, with the option of the wheel's zoom on
        ZoomOut,            // - (keypad - too) — one whole zoom level farther
    }

    /// <summary>Modal input layers, most-recently-pushed on top. Only the top context's polls succeed —
    /// the clean answer to "who owns ESC right now" (documentation_unity/controls.md).</summary>
    public enum InputContext { Gameplay, WindowModal, Dialog, Cutscene, TextEntry, Broadcast }

    /// <summary>Physical key reads — the seam EditMode tests fake. The default asks <see cref="GameInput"/>.</summary>
    public interface IKeySource
    {
        bool Down(KeyCode key);
        bool Held(KeyCode key);
    }

    /// <summary>Rebind persistence — the seam tests fake. The default wraps <see cref="PlayerPrefs"/>.</summary>
    public interface IKeyBindingStore
    {
        bool TryGet(GameAction action, out KeyCode key);
        void Set(GameAction action, KeyCode key);
        void Remove(GameAction action);
    }

    /// <summary>
    /// The central input service (documentation_unity/controls.md): one <c>action → key</c> map (defaults = the keys the
    /// game always used, rebinds persisted via the store) plus a modal context stack. Consumers POLL —
    /// <see cref="Down"/> succeeds only when the caller's declared context is topmost, so windows, dialog
    /// and cutscenes automatically mute gameplay hotkeys; <see cref="DownGlobal"/> bypasses the stack for
    /// debug/system keys (F1–F9, quicksave). Plain C#: construct with fakes in tests; the
    /// game gets its own from <see cref="GameApplication"/>, by injection.
    /// </summary>
    public sealed class InputMap
    {
        private readonly IKeySource _keys;
        private readonly IKeyBindingStore _store;
        private readonly Dictionary<GameAction, KeyCode> _bindings = new Dictionary<GameAction, KeyCode>();
        private readonly List<InputContext> _contexts = new List<InputContext>(); // stack; empty ⇒ Gameplay

        // Defaults — the bindings the game has always used (the diff against retail's keys is a follow-up).
        private static readonly (GameAction action, KeyCode key)[] Defaults =
        {
            (GameAction.Cancel, KeyCode.Escape),
            (GameAction.OpenMap, KeyCode.M),
            (GameAction.OpenLogbook, KeyCode.J),
            (GameAction.OpenCrafting, KeyCode.T),
            (GameAction.OpenSpellbook, KeyCode.V),
            (GameAction.OpenCharSheet, KeyCode.C),
            (GameAction.QuickSave, KeyCode.F7),
            (GameAction.RecenterCamera, KeyCode.Space),
            (GameAction.ToggleCombatMode, KeyCode.Tab),
            (GameAction.EndTurn, KeyCode.Return),
            (GameAction.ToggleWalkability, KeyCode.Alpha1),
            (GameAction.ToggleQuestDebug, KeyCode.Alpha2),
            (GameAction.ToggleRenderStats, KeyCode.Alpha3),
            (GameAction.ToggleFrameRate, KeyCode.Alpha4),
            (GameAction.SceneryDiagnostics, KeyCode.Alpha6),
            (GameAction.CombatMode, KeyCode.R),
            (GameAction.QuickLoad, KeyCode.F9),
            (GameAction.Rest, KeyCode.S),
            (GameAction.OpenSkills, KeyCode.K),
            (GameAction.OpenFate, KeyCode.F),
            (GameAction.OrderWalk, KeyCode.F1),
            (GameAction.OrderAttack, KeyCode.F2),
            (GameAction.OrderStayClose, KeyCode.F3),
            (GameAction.OrderSpreadOut, KeyCode.F4),
            (GameAction.OrderBackOff, KeyCode.F5),
            (GameAction.OrderFollow, KeyCode.F6),
            (GameAction.OpenInventory, KeyCode.I),
            (GameAction.ZoomIn, KeyCode.Equals),
            (GameAction.ZoomOut, KeyCode.Minus),
        };

        // Actions that answer only while Shift is held — the debug toggles, kept off the keys the game
        // itself uses. The key can be rebound; the Shift stays with the action.
        private static readonly HashSet<GameAction> ShiftChords = new HashSet<GameAction>
        {
            GameAction.ToggleWalkability,
            GameAction.ToggleQuestDebug,
            GameAction.ToggleRenderStats,
            GameAction.ToggleFrameRate,
            GameAction.SceneryDiagnostics,
        };

        /// <summary>The action's key counts only with Shift held (shown as "Shift+key").</summary>
        public static bool NeedsShift(GameAction action) => ShiftChords.Contains(action);

        // Fixed alternates (not rebindable): EndTurn also accepts keypad enter, the zoom keys the keypad's + and -.
        private static readonly Dictionary<GameAction, KeyCode> Alternates = new Dictionary<GameAction, KeyCode>
        {
            { GameAction.EndTurn, KeyCode.KeypadEnter },
            { GameAction.ZoomIn, KeyCode.KeypadPlus },
            { GameAction.ZoomOut, KeyCode.KeypadMinus },
        };

        public InputMap(IKeySource keys, IKeyBindingStore store)
        {
            _keys = keys;
            _store = store;
            foreach ((GameAction action, KeyCode def) in Defaults)
                _bindings[action] = store != null && store.TryGet(action, out KeyCode saved) ? saved : def;
        }

        /// <summary>The Controls page is waiting for the key of a rebind: every poll answers "no" until
        /// it is done, so the key being chosen does not also do what it is (or was) bound to.</summary>
        public bool IsCapturing { get; set; }

        /// <summary>The active (topmost) context; <see cref="InputContext.Gameplay"/> when nothing modal is up.</summary>
        public InputContext TopContext => _contexts.Count > 0 ? _contexts[_contexts.Count - 1] : InputContext.Gameplay;

        /// <summary>The action's key went down this frame AND the caller's <paramref name="context"/> is
        /// topmost. Gameplay hotkeys poll with the default; a modal (a window's ESC-close, a cutscene's
        /// abort) declares its own layer.</summary>
        public bool Down(GameAction action, InputContext context = InputContext.Gameplay)
            => TopContext == context && DownGlobal(action);

        // Enter opens the speech line. During turns Shift distinguishes it from EndTurn.
        public bool BroadcastPressed(bool turnBased)
        {
            if (IsCapturing || TopContext != InputContext.Gameplay) return false;
            if (turnBased && !_keys.Held(KeyCode.LeftShift) && !_keys.Held(KeyCode.RightShift)) return false;
            if (_keys.Down(KeyCode.KeypadEnter)) return true;
            return _keys.Down(KeyCode.Return) && (!TryFindAction(KeyCode.Return, out GameAction action) || action == GameAction.EndTurn);
        }

        /// <summary>The action's key is held AND the caller's context is topmost (camera pan etc.).</summary>
        public bool Held(GameAction action, InputContext context = InputContext.Gameplay)
            => !IsCapturing && TopContext == context && _keys.Held(_bindings[action]) && ShiftAgrees(action);

        /// <summary>Context-free key-down — debug/system keys (the debug toggles, quick save and load)
        /// that fire in any state.</summary>
        public bool DownGlobal(GameAction action)
            => !IsCapturing && ShiftAgrees(action) && (_keys.Down(_bindings[action]) ||
                                (Alternates.TryGetValue(action, out KeyCode alt) && _keys.Down(alt)));

        // A Shift chord needs Shift; a plain action does not mind it (Shift is also a movement modifier).
        private bool ShiftAgrees(GameAction action)
            => !NeedsShift(action) || _keys.Held(KeyCode.LeftShift) || _keys.Held(KeyCode.RightShift);

        public KeyCode BindingOf(GameAction action) => _bindings[action];

        /// <summary>Shift hotkeys yield to the current developer bindings, including rebinds.</summary>
        public bool ReservesShiftChord(KeyCode key)
            => TryFindAction(key, out GameAction action) && NeedsShift(action);

        /// <summary>The key an action has before any rebind.</summary>
        public static KeyCode DefaultOf(GameAction action)
        {
            foreach ((GameAction a, KeyCode key) in Defaults)
                if (a == action) return key;
            return KeyCode.None;
        }

        /// <summary>The action a key belongs to — by its binding or as a fixed alternate.</summary>
        public bool TryFindAction(KeyCode key, out GameAction owner)
        {
            foreach (KeyValuePair<GameAction, KeyCode> b in _bindings)
            {
                if (b.Value != key) continue;
                owner = b.Key;
                return true;
            }
            foreach (KeyValuePair<GameAction, KeyCode> alt in Alternates)
            {
                if (alt.Value != key) continue;
                owner = alt.Key;
                return true;
            }
            owner = default;
            return false;
        }

        /// <summary>Rebind an action (persisted; going back to the default key drops the stored rebind).
        /// Refused when the key already belongs to another action — the Controls page surfaces the
        /// conflict instead of silently stealing.</summary>
        public bool Rebind(GameAction action, KeyCode key)
        {
            if (key == KeyCode.None) return false;
            if (TryFindAction(key, out GameAction owner) && owner != action) return false;
            _bindings[action] = key;
            if (key == DefaultOf(action)) _store?.Remove(action);
            else _store?.Set(action, key);
            return true;
        }

        /// <summary>Restore every binding to its default and clear the persisted rebinds.</summary>
        public void ResetBindings()
        {
            foreach ((GameAction action, KeyCode def) in Defaults)
            {
                _bindings[action] = def;
                _store?.Remove(action);
            }
        }

        /// <summary>Enter a modal layer (a window opened, a dialog started, a cutscene began).</summary>
        public void PushContext(InputContext context) => _contexts.Add(context);

        /// <summary>Leave a modal layer — removes the topmost occurrence of <paramref name="context"/>, so
        /// out-of-order closes (two windows up, the lower one closes first) still balance.</summary>
        public void PopContext(InputContext context)
        {
            int i = _contexts.LastIndexOf(context);
            if (i >= 0) _contexts.RemoveAt(i);
        }
    }

    /// <summary>The runtime <see cref="IKeySource"/> — the keys of whatever devices
    /// <see cref="GameInput"/> listens to.</summary>
    public sealed class GameInputKeySource : IKeySource
    {
        private readonly GameInput _input;

        public GameInputKeySource(GameInput input) => _input = input;

        public bool Down(KeyCode key) => _input.KeyDown(key);

        public bool Held(KeyCode key) => _input.KeyHeld(key);
    }

    /// <summary>The runtime <see cref="IKeyBindingStore"/> — <c>PlayerPrefs["arcanum.key.&lt;action&gt;"]</c>.</summary>
    public sealed class PlayerPrefsBindingStore : IKeyBindingStore
    {
        private static string Key(GameAction action) => "arcanum.key." + action;

        public bool TryGet(GameAction action, out KeyCode key)
        {
            // A stored code that is not a key of the keyboard (the table knows no such key) would never
            // fire: the action then keeps its default.
            int v = PlayerPrefs.GetInt(Key(action), -1);
            key = (KeyCode)v;
            return v >= 0 && KeyCodeMap.IsMapped(key);
        }

        public void Set(GameAction action, KeyCode key) => PlayerPrefs.SetInt(Key(action), (int)key);

        public void Remove(GameAction action) => PlayerPrefs.DeleteKey(Key(action));
    }
}
