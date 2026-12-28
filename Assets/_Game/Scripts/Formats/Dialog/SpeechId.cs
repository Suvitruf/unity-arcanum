using System;

namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// The recording of a spoken line: the number of the script whose dialog the line is from, and the
    /// number of the recording among that script's own (dialog.c <c>sub_4189C0</c>, retail 0x4189C0, packs
    /// the two into one integer). An NPC line names its recording in the test field, which an NPC line has
    /// no other use for. The files are <c>sound/speech/&lt;script&gt;/v&lt;number&gt;_&lt;m|f&gt;.mp3</c>.
    /// </summary>
    public readonly struct SpeechId : IEquatable<SpeechId>
    {
        public readonly int Script;
        public readonly int Number;

        public SpeechId(int script, int number)
        {
            Script = script & 0x7FFF;
            Number = number & 0xFFFF;
        }

        /// <summary>No recording was ever meant for the line. It leaves the voice that is heard alone, while
        /// a line that names a missing file cuts it off (<c>dialog_ui_speech_start</c>, retail 0x5688D0).</summary>
        public bool IsNone => Script == 0;

        /// <summary>The recording an NPC line of a dialog names; none when its test field is blank
        /// (<c>dialog_entry_copy</c>, retail 0x417E20, drops such a field) or the dialog has no number.</summary>
        public static SpeechId Of(int script, in DialogLine line)
            => script <= 0 || !line.IsNpcSpeech || string.IsNullOrWhiteSpace(line.Test) ? default : new SpeechId(script, DlgReader.Atoi(line.Test));

        /// <summary>The recording as it is addressed to a man or to a woman.</summary>
        public string PathFor(bool listenerIsMale) => $"sound/speech/{Script:D5}/v{Number}_{(listenerIsMale ? 'm' : 'f')}.mp3";

        /// <summary>The file to play, or null when there is none. Few lines were recorded a second time for
        /// a woman: the rest of them are heard as they are said to a man.</summary>
        public string FindFile(bool listenerIsMale, Func<string, bool> exists)
        {
            if (IsNone) return null;
            string path = PathFor(listenerIsMale);
            if (exists(path)) return path;
            if (listenerIsMale) return null;
            path = PathFor(true);
            return exists(path) ? path : null;
        }

        public bool Equals(SpeechId other) => Script == other.Script && Number == other.Number;

        public override bool Equals(object obj) => obj is SpeechId other && Equals(other);

        public override int GetHashCode() => (Script << 16) | Number;

        public override string ToString() => IsNone ? "none" : $"{Script}/{Number}";
    }
}
