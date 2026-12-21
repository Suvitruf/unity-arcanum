using System;
using System.Linq;
using Arcanum.Runtime.Controls;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>What the Controls page lists and how it writes actions and keys.</summary>
    public sealed class ControlNamesTests
    {
        [Test]
        public void EveryActionButCancelIsListedOnce()
        {
            GameAction[] expected = ((GameAction[])Enum.GetValues(typeof(GameAction))).Where(a => a != GameAction.Cancel).ToArray();
            CollectionAssert.AreEquivalent(expected, ControlNames.Listed);
        }

        [Test]
        public void EveryActionHasANameOfItsOwn()
        {
            string[] names = ((GameAction[])Enum.GetValues(typeof(GameAction))).Select(ControlNames.ActionName).ToArray();
            Assert.That(names, Is.Unique);
            Assert.That(names, Has.None.Empty);
        }

        [Test]
        public void KeysAreWrittenTheWayTheyArePrinted()
        {
            Assert.That(ControlNames.KeyName(KeyCode.M), Is.EqualTo("M"));
            Assert.That(ControlNames.KeyName(KeyCode.F12), Is.EqualTo("F12"));
            Assert.That(ControlNames.KeyName(KeyCode.Alpha7), Is.EqualTo("7"));
            Assert.That(ControlNames.KeyName(KeyCode.Keypad3), Is.EqualTo("Num 3"));
            Assert.That(ControlNames.KeyName(KeyCode.Return), Is.EqualTo("Enter"));
            Assert.That(ControlNames.KeyName(KeyCode.BackQuote), Is.EqualTo("` / ~"));
            Assert.That(ControlNames.KeyName(KeyCode.PageUp), Is.EqualTo("Page Up"));
            Assert.That(ControlNames.KeyName(KeyCode.LeftShift), Is.EqualTo("Left Shift"));
            Assert.That(ControlNames.KeyName(KeyCode.Space), Is.EqualTo("Space"));
        }

        [Test]
        public void OnlyKeyboardKeysOtherThanEscCanBeBound()
        {
            Assert.That(ControlNames.IsBindable(KeyCode.M), Is.True);
            Assert.That(ControlNames.IsBindable(KeyCode.RightAlt), Is.True);
            Assert.That(ControlNames.IsBindable(KeyCode.Escape), Is.False);
            Assert.That(ControlNames.IsBindable(KeyCode.None), Is.False);
            Assert.That(ControlNames.IsBindable(KeyCode.Mouse0), Is.False);
            Assert.That(ControlNames.IsBindable(KeyCode.JoystickButton0), Is.False);
        }

        [Test]
        public void TheDefaultKeysAreAllBindable()
        {
            foreach (GameAction action in ControlNames.Listed)
                Assert.That(ControlNames.IsBindable(InputMap.DefaultOf(action)), Is.True, action.ToString());
        }
    }
}
