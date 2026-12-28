namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// What an NPC says: the text and the recording that goes with it. A plain string is a line without a
    /// recording, as every line of the generated tables is.
    /// </summary>
    public sealed class SpokenLine
    {
        public readonly string Text;
        public readonly SpeechId Speech;

        public SpokenLine(string text, SpeechId speech = default)
        {
            Text = text ?? "";
            Speech = speech;
        }

        /// <summary>The same recording under another text (a price put in, a headline put before it).</summary>
        public SpokenLine WithText(string text) => new SpokenLine(text, Speech);

        public static implicit operator SpokenLine(string text) => text == null ? null : new SpokenLine(text);

        public override string ToString() => Text;
    }
}
