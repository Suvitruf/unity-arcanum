using System.Collections.Generic;
using Arcanum.Formats.Dialog;

namespace Arcanum.Formats.Text
{
    /// <summary>The language the game speaks: the texts of the install and the mods with the lines of a
    /// <see cref="Translation"/> in place of those it has. They come here in Unicode already, each by the
    /// <see cref="CodePage"/> of its layer (<c>DatVirtualFileSystem.ReadText</c>).</summary>
    public sealed class TextLanguage
    {
        private readonly Translation _translation;

        public TextLanguage(Translation translation = null) => _translation = translation;

        /// <summary>A text of our own, which no file of the install has. It is asked for by its English words.</summary>
        public string Own(string english) => _translation?.Own(english) ?? english;

        /// <summary>The same with values in the places <c>%1</c>, <c>%2</c>.</summary>
        public string Own(string english, params object[] values)
        {
            string text = Own(english);
            for (int i = 0; i < values.Length; i++) text = text.Replace("%" + (i + 1), values[i]?.ToString());
            return text;
        }

        /// <summary>A message file as it is to be read.</summary>
        public MesFile Apply(string path, MesFile file)
        {
            Translation.Words words = _translation?.Open(path.Substring(0, path.Length - ".mes".Length));
            if (words == null) return file;
            var entries = new List<KeyValuePair<int, string>>(file.Count);
            foreach (KeyValuePair<int, string> line in file.Entries)
                entries.Add(words.TryGet(line.Key, line.Value, out string translated, out _) ? new KeyValuePair<int, string>(line.Key, translated) : line);
            return new MesFile(entries);
        }

        /// <summary>Gives the lines of a dialog their words. Its rules stay as they are.</summary>
        internal void Apply(int number, DialogScript script)
        {
            Translation.Words words = _translation?.Open("dlg/" + number.ToString("D5"));
            if (words == null) return;
            script.Reword(line => !line.IsToken && words.TryGet(line.Num, line.Text, out string text, out string womanText)
                ? Translated(line, text, womanText) : line);
        }

        // The third field of a line is what an NPC says to a woman, but for an answer it is the sex the answer is meant for.
        private static DialogLine Translated(in DialogLine line, string text, string womanText)
        {
            if (!line.IsNpcSpeech) return line.WithWords(text, line.Text2, womanText);
            // One text for both is written once. Where the original has two, both are asked for by name.
            if (womanText.Length == 0 && !string.IsNullOrWhiteSpace(line.Text2)) womanText = text;
            return line.WithWords(text, womanText, null);
        }
    }
}
