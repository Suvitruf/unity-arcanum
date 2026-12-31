using System.IO;
using System.Linq;
using System.Text;
using Arcanum.Formats.Database;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The letters that the bytes of a text stand for (<see cref="CodePage"/>, documentation_unity/mods.md).</summary>
    public sealed class CodePageTests
    {
        private static byte[] Bytes(params int[] codes) => codes.Select(code => (byte)code).ToArray();

        private static byte[] Line(params byte[] words) => Encoding.ASCII.GetBytes("{1}{").Concat(words).Concat(Encoding.ASCII.GetBytes("}\r\n")).ToArray();

        // "Hello, world" in Russian, in the page 1251.
        private static readonly byte[] Russian = Bytes(0xCF, 0xF0, 0xE8, 0xE2, 0xE5, 0xF2, 0x2C, 0x20, 0xEC, 0xE8, 0xF0);
        private const string RussianWords = "\u041f\u0440\u0438\u0432\u0435\u0442, \u043c\u0438\u0440";

        // "deja vu" with its accents.
        private static readonly byte[] French = Bytes('d', 0xE9, 'j', 0xE0, ' ', 'v', 'u');

        [Test]
        public void AByteBecomesTheLetterOfItsPage()
        {
            Assert.AreEqual(RussianWords, CodePage.Cyrillic.Decode(Russian));
            Assert.AreEqual("\u0401\u0451\u2116\u0456\u0457", CodePage.Cyrillic.Decode(Bytes(0xA8, 0xB8, 0xB9, 0xB3, 0xBF)));
            Assert.AreEqual("\u0142\u00f3\u017c\u011b", CodePage.CentralEuropean.Decode(Bytes(0xB3, 0xF3, 0xBF, 0xEC)));
            Assert.AreEqual("\u2019\u00e9", CodePage.Western.Decode(Bytes(0x92, 0xE9)));
            Assert.AreEqual(RussianWords, CodePage.Unicode.Decode(Encoding.UTF8.GetBytes(RussianWords)));
        }

        [Test]
        public void EveryCodeHasALetterOfItsOwn()
        {
            foreach (CodePage page in new[] { CodePage.Western, CodePage.CentralEuropean, CodePage.Cyrillic })
            {
                for (int code = 0; code <= byte.MaxValue; code++)
                {
                    Assert.IsTrue(page.TryCode(page.CharAt(code), out byte back), $"{page.Name}, code {code:X2}");
                    Assert.AreEqual(code, back);
                    if (code < 0x80) Assert.AreEqual((char)code, page.CharAt(code));
                }
            }
        }

        [Test]
        public void ALetterOfAnotherPageHasNoCode()
        {
            Assert.IsFalse(CodePage.Western.TryCode('\u0416', out _));
            Assert.IsFalse(CodePage.Cyrillic.TryCode('\u00EB', out _));
        }

        /// <summary>A name in a file of objects is read a byte to a character first.</summary>
        [Test]
        public void ATextOfBytesBecomesLettersOnce()
        {
            Assert.AreEqual("\u201CDon\u2019t\u201D \u00EB", CodePage.Western.Decode("\u0093Don\u0092t\u0094 \u00EB"));
            string raw = new string(Russian.Select(one => (char)one).ToArray()), unicode = new string(Encoding.UTF8.GetBytes(RussianWords).Select(one => (char)one).ToArray());
            Assert.AreEqual(RussianWords, CodePage.Cyrillic.Decode(raw));
            Assert.AreEqual(RussianWords, CodePage.Unicode.Decode(unicode));
            foreach (CodePage page in CodePage.All) Assert.AreSame(RussianWords, page.Decode(RussianWords), page.Name);
        }

        [Test]
        public void ALetterFindsItsPictureInTheFontsOfTheOriginal()
        {
            CollectionAssert.AreEqual(Russian, RussianWords.Select(CodePage.ByteOf));
            CollectionAssert.AreEqual(Bytes(0xE9, 0x92, 0xB3, '?'), "\u00e9\u2019\u0142\u4e00".Select(CodePage.ByteOf));
        }

        [Test]
        public void ThePageIsToldByTheTexts()
        {
            byte[] english = Line(Encoding.ASCII.GetBytes("Hello there")), french = Line(French.Concat(Encoding.ASCII.GetBytes(" un vieux coeur")).Concat(Bytes(' ', 'c', 0x9C, 'u', 'r')).ToArray()),
                polish = Line(Bytes(0xB3, 0xF3, 'd', 0x9F).Concat(Encoding.ASCII.GetBytes(" jest stara i drewniana")).ToArray()), korean = Line(Bytes(0xB4, 0xEB, 0xC8, 0xAD, 0xB0, 0xA1, 0xB4, 0xD9, 0xB5, 0xC1));
            Assert.AreSame(CodePage.Western, CodePage.Guess(new[] { english }));
            Assert.AreSame(CodePage.Western, CodePage.Guess(new[] { english, french }));
            Assert.AreSame(CodePage.CentralEuropean, CodePage.Guess(new[] { english, polish }));
            Assert.AreSame(CodePage.Cyrillic, CodePage.Guess(new[] { english, Line(Russian) }));
            Assert.AreSame(CodePage.Unicode, CodePage.Guess(new[] { english, Line(Encoding.UTF8.GetBytes(RussianWords)) }));
            Assert.AreSame(CodePage.Western, CodePage.Guess(new[] { korean }), "it is not known, so nothing is changed");
        }

        [Test]
        public void EveryModHasItsOwnLetters()
        {
            string folder = Path.Combine(Path.GetTempPath(), "arcanum-letters-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                foreach (string mod in new[] { "russian", "french" }) Directory.CreateDirectory(Path.Combine(folder, mod, "mes"));
                File.WriteAllBytes(Path.Combine(folder, "russian/mes/a.mes"), Line(Russian));
                File.WriteAllBytes(Path.Combine(folder, "french/mes/a.mes"), Line(French));
                File.WriteAllBytes(Path.Combine(folder, "french/mes/b.mes"), Line(French));
                using var files = new DatVirtualFileSystem();
                foreach (string mod in new[] { "russian", "french" })
                {
                    files.Owner = mod;
                    files.MountFolder(Path.Combine(folder, mod));
                }
                foreach (string mod in new[] { "russian", "french" }) files.SetCodePage(mod, CodePage.Guess(files.SampleTexts(mod, 10)));
                Assert.AreEqual((RussianWords, "d\u00e9j\u00e0 vu"), (MesReader.Read(files.ReadText("mes/a.mes")).Get(1), MesReader.Read(files.ReadText("mes/b.mes")).Get(1)));
                Assert.AreEqual(("russian", "french"), (files.OwnerOf("mes/a.mes"), files.OwnerOf("MES/B.mes")));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void ATranslatedTalkKeepsItsRules()
        {
            byte[] talk = Encoding.ASCII.GetBytes("{1}{").Concat(Russian).Concat(Encoding.ASCII.GetBytes("}{}{}{lf1 1}{5}{gf2 1}\r\n")).ToArray();
            DialogScript script = DlgReader.Read(CodePage.Cyrillic.Decode(talk));
            Assert.IsTrue(script.TryGet(1, out DialogLine line));
            Assert.AreEqual((RussianWords, "lf1 1", 5, "gf2 1"), (line.Text, line.Test, line.Target, line.Effect));
        }
    }
}
