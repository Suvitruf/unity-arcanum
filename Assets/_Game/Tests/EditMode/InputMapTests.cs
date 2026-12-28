using System.Collections.Generic;
using Arcanum.Runtime.Controls;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The central input map + context stack (documentation_unity/controls.md): bindings, rebinding/persistence,
    /// and the modal gating that mutes gameplay hotkeys under windows/cutscenes.</summary>
    public sealed class InputMapTests
    {
        private sealed class FakeKeys : IKeySource
        {
            public readonly HashSet<KeyCode> DownKeys = new HashSet<KeyCode>();
            public readonly HashSet<KeyCode> HeldKeys = new HashSet<KeyCode>();
            public bool Down(KeyCode key) => DownKeys.Contains(key);
            public bool Held(KeyCode key) => HeldKeys.Contains(key);
        }

        private sealed class FakeStore : IKeyBindingStore
        {
            public readonly Dictionary<GameAction, KeyCode> Saved = new Dictionary<GameAction, KeyCode>();
            public bool TryGet(GameAction action, out KeyCode key) => Saved.TryGetValue(action, out key);
            public void Set(GameAction action, KeyCode key) => Saved[action] = key;
            public void Remove(GameAction action) => Saved.Remove(action);
        }

        private static (InputMap map, FakeKeys keys, FakeStore store) Make()
        {
            var keys = new FakeKeys();
            var store = new FakeStore();
            return (new InputMap(keys, store), keys, store);
        }

        [TestCase(KeyCode.Return)]
        [TestCase(KeyCode.KeypadEnter)]
        public void SpeechUsesEnterOutsideTurnsAndShiftEnterDuringTurns(KeyCode key)
        {
            var (map, keys, _) = Make();
            keys.DownKeys.Add(key);
            Assert.IsTrue(map.BroadcastPressed(false));
            Assert.IsFalse(map.BroadcastPressed(true));
            Assert.IsTrue(map.Down(GameAction.EndTurn));
            keys.HeldKeys.Add(KeyCode.LeftShift);
            Assert.IsTrue(map.BroadcastPressed(true));
            map.PushContext(InputContext.Broadcast);
            Assert.IsFalse(map.Down(GameAction.EndTurn));
            Assert.IsFalse(map.BroadcastPressed(false));
            map.PopContext(InputContext.Broadcast);
            map.PushContext(InputContext.Dialog);
            Assert.IsFalse(map.BroadcastPressed(false));
            map.PopContext(InputContext.Dialog);
            map.IsCapturing = true;
            Assert.IsFalse(map.BroadcastPressed(false));
        }

        [Test]
        public void ShiftHotkeysYieldOnlyToCurrentDeveloperChords()
        {
            var (map, _, store) = Make();
            Assert.IsFalse(map.ReservesShiftChord(KeyCode.Alpha5));
            Assert.IsTrue(map.ReservesShiftChord(KeyCode.Alpha6));
            Assert.IsTrue(map.Rebind(GameAction.SceneryDiagnostics, KeyCode.Alpha5));
            var loaded = new InputMap(new FakeKeys(), store);
            Assert.IsTrue(loaded.ReservesShiftChord(KeyCode.Alpha5));
            Assert.IsFalse(loaded.ReservesShiftChord(KeyCode.Alpha6));
            Assert.IsFalse(loaded.ReservesShiftChord(KeyCode.M));
            Assert.IsFalse(loaded.ReservesShiftChord(KeyCode.Alpha0));
        }

        [Test]
        public void DefaultBindings_MatchTheLegacyKeys()
        {
            var (map, _, _) = Make();
            Assert.That(map.BindingOf(GameAction.OpenMap), Is.EqualTo(KeyCode.M));
            Assert.That(map.BindingOf(GameAction.Cancel), Is.EqualTo(KeyCode.Escape));
            Assert.That(map.BindingOf(GameAction.QuickSave), Is.EqualTo(KeyCode.F7));
            Assert.That(map.BindingOf(GameAction.QuickLoad), Is.EqualTo(KeyCode.F9));
        }

        [Test]
        public void GroupOrdersSitOnTheEnginesFunctionKeys()
        {
            // intgame.c: F1–F6 send broadcast.mes 500–505.
            var (map, _, _) = Make();
            Assert.That(map.BindingOf(GameAction.OrderWalk), Is.EqualTo(KeyCode.F1));
            Assert.That(map.BindingOf(GameAction.OrderAttack), Is.EqualTo(KeyCode.F2));
            Assert.That(map.BindingOf(GameAction.OrderStayClose), Is.EqualTo(KeyCode.F3));
            Assert.That(map.BindingOf(GameAction.OrderSpreadOut), Is.EqualTo(KeyCode.F4));
            Assert.That(map.BindingOf(GameAction.OrderBackOff), Is.EqualTo(KeyCode.F5));
            Assert.That(map.BindingOf(GameAction.OrderFollow), Is.EqualTo(KeyCode.F6));
        }

        [Test]
        public void DebugTogglesNeedShift()
        {
            var (map, keys, _) = Make();
            Assert.That(InputMap.NeedsShift(GameAction.ToggleQuestDebug), Is.True);
            Assert.That(InputMap.NeedsShift(GameAction.OpenMap), Is.False);
            Assert.That(ControlNames.BindingName(map, GameAction.ToggleQuestDebug), Is.EqualTo("Shift+2"));
            Assert.That(ControlNames.BindingName(map, GameAction.OpenMap), Is.EqualTo("M"));

            keys.DownKeys.Add(KeyCode.Alpha2);
            Assert.That(map.DownGlobal(GameAction.ToggleQuestDebug), Is.False, "the digit alone does nothing");
            keys.HeldKeys.Add(KeyCode.RightShift);
            Assert.That(map.DownGlobal(GameAction.ToggleQuestDebug), Is.True);

            // A plain action does not mind Shift being down.
            keys.DownKeys.Add(KeyCode.M);
            Assert.That(map.Down(GameAction.OpenMap), Is.True);

            // Rebinding moves the key; the Shift stays with the action.
            Assert.That(map.Rebind(GameAction.ToggleQuestDebug, KeyCode.Q), Is.True);
            Assert.That(ControlNames.BindingName(map, GameAction.ToggleQuestDebug), Is.EqualTo("Shift+Q"));
        }

        [Test]
        public void Down_FiresOnlyInTheTopContext()
        {
            var (map, keys, _) = Make();
            keys.DownKeys.Add(KeyCode.M);
            Assert.That(map.Down(GameAction.OpenMap), Is.True); // Gameplay is top by default

            map.PushContext(InputContext.WindowModal);
            Assert.That(map.Down(GameAction.OpenMap), Is.False);                            // muted under a window
            Assert.That(map.Down(GameAction.OpenMap, InputContext.WindowModal), Is.True);   // the window's own layer

            map.PopContext(InputContext.WindowModal);
            Assert.That(map.Down(GameAction.OpenMap), Is.True);
        }

        [Test]
        public void DownGlobal_BypassesTheStack()
        {
            var (map, keys, _) = Make();
            keys.DownKeys.Add(KeyCode.F7);
            map.PushContext(InputContext.Cutscene);
            Assert.That(map.Down(GameAction.QuickSave), Is.False);
            Assert.That(map.DownGlobal(GameAction.QuickSave), Is.True);
        }

        [Test]
        public void PopRemovesTheTopmostOccurrence_OutOfOrderClosesBalance()
        {
            var (map, _, _) = Make();
            map.PushContext(InputContext.WindowModal); // window A
            map.PushContext(InputContext.WindowModal); // window B
            map.PushContext(InputContext.Dialog);
            map.PopContext(InputContext.WindowModal);  // A closes under the dialog
            Assert.That(map.TopContext, Is.EqualTo(InputContext.Dialog));
            map.PopContext(InputContext.Dialog);
            Assert.That(map.TopContext, Is.EqualTo(InputContext.WindowModal)); // B still up
            map.PopContext(InputContext.WindowModal);
            Assert.That(map.TopContext, Is.EqualTo(InputContext.Gameplay));
        }

        [Test]
        public void Rebind_PersistsAndRefusesConflicts()
        {
            var (map, keys, store) = Make();
            Assert.That(map.Rebind(GameAction.OpenMap, KeyCode.N), Is.True);
            Assert.That(store.Saved[GameAction.OpenMap], Is.EqualTo(KeyCode.N));
            keys.DownKeys.Add(KeyCode.N);
            Assert.That(map.Down(GameAction.OpenMap), Is.True);

            Assert.That(map.Rebind(GameAction.OpenLogbook, KeyCode.N), Is.False); // N is taken
            Assert.That(map.BindingOf(GameAction.OpenLogbook), Is.EqualTo(KeyCode.J));
            Assert.That(map.Rebind(GameAction.OpenLogbook, KeyCode.None), Is.False);
        }

        [Test]
        public void Rebind_BackToTheDefaultDropsTheStoredKey()
        {
            var (map, _, store) = Make();
            map.Rebind(GameAction.OpenMap, KeyCode.N);
            Assert.That(map.Rebind(GameAction.OpenMap, KeyCode.M), Is.True);
            Assert.That(map.BindingOf(GameAction.OpenMap), Is.EqualTo(KeyCode.M));
            Assert.That(store.Saved.ContainsKey(GameAction.OpenMap), Is.False);
            Assert.That(InputMap.DefaultOf(GameAction.OpenMap), Is.EqualTo(KeyCode.M));
        }

        [Test]
        public void Rebind_RefusesTheFixedAlternateOfAnotherAction()
        {
            var (map, _, _) = Make();
            Assert.That(map.Rebind(GameAction.OpenMap, KeyCode.KeypadEnter), Is.False); // End turn's second key
            Assert.That(map.TryFindAction(KeyCode.KeypadEnter, out GameAction owner), Is.True);
            Assert.That(owner, Is.EqualTo(GameAction.EndTurn));
            Assert.That(map.Rebind(GameAction.EndTurn, KeyCode.KeypadEnter), Is.True);  // its own is fine
        }

        [Test]
        public void TryFindAction_NamesTheOwnerOfAKey()
        {
            var (map, _, _) = Make();
            Assert.That(map.TryFindAction(KeyCode.J, out GameAction owner), Is.True);
            Assert.That(owner, Is.EqualTo(GameAction.OpenLogbook));
            Assert.That(map.TryFindAction(KeyCode.F12, out _), Is.False);
        }

        [Test]
        public void Capturing_MutesEveryPoll()
        {
            var (map, keys, _) = Make();
            keys.DownKeys.Add(KeyCode.M);
            keys.DownKeys.Add(KeyCode.F7);
            keys.HeldKeys.Add(KeyCode.Space);
            map.IsCapturing = true;
            Assert.That(map.Down(GameAction.OpenMap), Is.False);
            Assert.That(map.DownGlobal(GameAction.QuickSave), Is.False);
            Assert.That(map.Held(GameAction.RecenterCamera), Is.False);
            map.IsCapturing = false;
            Assert.That(map.Down(GameAction.OpenMap), Is.True);
            Assert.That(map.DownGlobal(GameAction.QuickSave), Is.True);
        }

        [Test]
        public void SavedRebinds_LoadOnConstruction_AndResetRestoresDefaults()
        {
            var store = new FakeStore();
            store.Saved[GameAction.OpenMap] = KeyCode.N;
            var map = new InputMap(new FakeKeys(), store);
            Assert.That(map.BindingOf(GameAction.OpenMap), Is.EqualTo(KeyCode.N));

            map.ResetBindings();
            Assert.That(map.BindingOf(GameAction.OpenMap), Is.EqualTo(KeyCode.M));
            Assert.That(store.Saved.ContainsKey(GameAction.OpenMap), Is.False);
        }

        [Test]
        public void EndTurn_AcceptsTheKeypadAlternate()
        {
            var (map, keys, _) = Make();
            keys.DownKeys.Add(KeyCode.KeypadEnter);
            Assert.That(map.Down(GameAction.EndTurn), Is.True);
        }

        [Test]
        public void ZoomSitsOnEqualsAndMinusWithTheKeypadAsAlternate()
        {
            var (map, keys, _) = Make();
            Assert.That(map.BindingOf(GameAction.ZoomIn), Is.EqualTo(KeyCode.Equals));
            Assert.That(map.BindingOf(GameAction.ZoomOut), Is.EqualTo(KeyCode.Minus));
            keys.DownKeys.Add(KeyCode.KeypadPlus);
            Assert.That(map.Down(GameAction.ZoomIn), Is.True);
            Assert.That(map.Down(GameAction.ZoomOut), Is.False);
            keys.DownKeys.Clear();
            keys.DownKeys.Add(KeyCode.KeypadMinus);
            Assert.That(map.Down(GameAction.ZoomOut), Is.True);
        }

        [Test]
        public void Held_IsContextGatedToo()
        {
            var (map, keys, _) = Make();
            keys.HeldKeys.Add(KeyCode.Space);
            Assert.That(map.Held(GameAction.RecenterCamera), Is.True);
            map.PushContext(InputContext.WindowModal);
            Assert.That(map.Held(GameAction.RecenterCamera), Is.False);
        }
    }
}
