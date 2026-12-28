using Arcanum.Runtime.UI;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Arcanum.Formats.Tests
{
    public sealed class HotkeyDragSourceTests
    {
        private GameObject _root;
        private HotkeyDrag _drag;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("drag sources");
            _drag = new HotkeyDrag();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
        }

        private HotkeyDragSource Source(HotkeyKind kind, int data)
        {
            var go = new GameObject(kind.ToString());
            go.transform.SetParent(_root.transform, false);
            var source = go.AddServed<HotkeyDragSource>(services => services.RegisterSingleton(_drag));
            source.Kind = kind;
            source.Data = data;
            return source;
        }

        private static PointerEventData Drag(HotkeyDragSource source,
            PointerEventData.InputButton button = PointerEventData.InputButton.Right)
        {
            var e = new PointerEventData(null)
            {
                button = button,
                pointerDrag = source.gameObject,
            };
            source.OnBeginDrag(e);
            return e;
        }

        [Test]
        public void WhatIsTakenUpStaysTheSameWhateverTheButtonStandsForLater()
        {
            HotkeyDragSource spell = Source(HotkeyKind.Spell, 12);
            Drag(spell);
            spell.Kind = HotkeyKind.ItemSpell;
            spell.Data = 40;
            Assert.AreEqual(HotkeyKind.Spell, _drag.Carried(isHeld: true).Kind);
            Assert.AreEqual(12, _drag.Carried(isHeld: true).Data);
            Assert.AreEqual(12, spell.Cargo.Data);
        }

        [Test]
        public void ItOutlivesItsTabButNotTheRelease()
        {
            HotkeyDragSource skill = Source(HotkeyKind.Skill, 2);
            PointerEventData e = Drag(skill);
            skill.gameObject.SetActive(false);
            Assert.AreEqual(HotkeyKind.Skill, _drag.Carried(isHeld: true).Kind, "the tab was closed, the button is still held");

            ExecuteEvents.Execute(skill.gameObject, e, ExecuteEvents.endDragHandler);
            Assert.AreEqual(HotkeyKind.Skill, skill.Cargo.Kind, "nobody that is hidden hears of the end");
            Assert.AreEqual(HotkeyKind.None, _drag.Carried(isHeld: false).Kind);
            Assert.AreEqual(HotkeyKind.None, skill.Cargo.Kind);
        }

        [Test]
        public void TheEndOfTheDragAndTheNextOneBothPutItDown()
        {
            HotkeyDragSource first = Source(HotkeyKind.Skill, 0), second = Source(HotkeyKind.Spell, 7);
            PointerEventData e = Drag(first);
            first.OnEndDrag(e);
            Assert.AreEqual(HotkeyKind.None, _drag.Carried(isHeld: true).Kind);

            Drag(first);
            Drag(second);
            Assert.AreEqual(7, _drag.Carried(isHeld: true).Data);
            Assert.AreEqual(HotkeyKind.None, first.Cargo.Kind);
            e = Drag(second, PointerEventData.InputButton.Left);
            Assert.AreEqual(HotkeyKind.None, _drag.Carried(isHeld: true).Kind, "the left button carries nothing");
            second.OnEndDrag(e);
        }

        [Test]
        public void AnEmptySlotCarriesNothing()
        {
            Drag(Source(HotkeyKind.Spell, -1));
            Assert.AreEqual(HotkeyKind.None, _drag.Carried(isHeld: true).Kind);
        }
    }
}
