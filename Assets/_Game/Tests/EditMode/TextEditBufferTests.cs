using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public class TextEditBufferTests
    {
        private static TextEditBuffer Typed(string text, int size = 50)
        {
            var buffer = new TextEditBuffer(size);
            buffer.Focus("");
            foreach (char ch in text) buffer.Type(ch);
            return buffer;
        }

        [Test]
        public void FocusPutsTheCursorAtTheEnd()
        {
            var buffer = new TextEditBuffer(50);
            buffer.Focus("cave");
            Assert.AreEqual(4, buffer.Position);
            buffer.Type('s');
            Assert.AreEqual("caves", buffer.Text);
        }

        [Test]
        public void TheFieldHoldsOneCharacterLessThanItsSize()
        {
            TextEditBuffer buffer = Typed(new string('a', 60));
            Assert.AreEqual(49, buffer.Text.Length);
            Assert.IsFalse(buffer.Type('b'));
            buffer.Press(TextEditKey.Home);
            Assert.IsFalse(buffer.Type('b'), "a full field takes nothing in insert mode");
        }

        [Test]
        public void ControlCharactersAreRefused()
        {
            TextEditBuffer buffer = Typed("a");
            Assert.IsFalse(buffer.Type('\t'));
            Assert.IsFalse(buffer.Type("\U0001D11E"[0]), "half of a pair");
            Assert.IsTrue(buffer.Type('é'));
            Assert.IsTrue(buffer.Type('\u0416'));
            Assert.AreEqual("aé\u0416", buffer.Text);
        }

        [Test]
        public void TypingInsertsAtTheCursor()
        {
            TextEditBuffer buffer = Typed("ac");
            buffer.Press(TextEditKey.Left);
            buffer.Type('b');
            Assert.AreEqual("abc", buffer.Text);
            Assert.AreEqual(2, buffer.Position);
        }

        [Test]
        public void OverwriteModeReplacesAndThenAppends()
        {
            TextEditBuffer buffer = Typed("abc");
            buffer.Press(TextEditKey.Home);
            buffer.Press(TextEditKey.Insert);
            foreach (char ch in "xyzw") buffer.Type(ch);
            Assert.AreEqual("xyzw", buffer.Text);
        }

        [Test]
        public void BackspaceAndDeleteRemoveAroundTheCursor()
        {
            TextEditBuffer buffer = Typed("abcd");
            buffer.Press(TextEditKey.Left);
            buffer.Press(TextEditKey.Left);
            buffer.Press(TextEditKey.Backspace);
            Assert.AreEqual("acd", buffer.Text);
            buffer.Press(TextEditKey.Delete);
            Assert.AreEqual("ad", buffer.Text);
            Assert.AreEqual(1, buffer.Position);
            buffer.Press(TextEditKey.Home);
            buffer.Press(TextEditKey.Backspace);
            Assert.AreEqual("ad", buffer.Text);
        }

        [Test]
        public void TheVerticalArrowsJumpFortyCharactersWhenThereIsRoom()
        {
            TextEditBuffer buffer = Typed(new string('a', 45));
            buffer.Press(TextEditKey.PageLeft);
            Assert.AreEqual(5, buffer.Position);
            buffer.Press(TextEditKey.PageLeft);
            Assert.AreEqual(5, buffer.Position, "less than forty to the left: no move");
            buffer.Press(TextEditKey.PageRight);
            Assert.AreEqual(5, buffer.Position, "5 + 40 is the end of the text, which is not inside it");
            buffer.Press(TextEditKey.Left);
            buffer.Press(TextEditKey.PageRight);
            Assert.AreEqual(44, buffer.Position);
        }

        [Test]
        public void ClearEmptiesAndRestoreBringsBackTheStartingText()
        {
            var buffer = new TextEditBuffer(50);
            buffer.Focus("old mine");
            buffer.Clear();
            Assert.AreEqual("", buffer.Text);
            Assert.AreEqual(0, buffer.Position);
            buffer.Type('x');
            buffer.Restore();
            Assert.AreEqual("old mine", buffer.Text);
        }
    }
}
