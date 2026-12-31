using System.IO;
using System.Linq;
using System.Text;
using Arcanum.Formats.Database;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The letters of the translations (documentation_unity/mods.md).</summary>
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
            Assert.AreEqual("\u0092\u00e9", CodePage.Western.Decode(Bytes(0x92, 0xE9)), "the bytes of the original stay as they are");
            Assert.AreEqual(RussianWords, CodePage.Unicode.Decode(Encoding.UTF8.GetBytes(RussianWords)));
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
