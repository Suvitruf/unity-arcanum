using System;

namespace Arcanum.Formats.Text
{
    /// <summary>The metrics of one engine bitmap font — an interface art whose frames are the glyphs.</summary>
    public interface ITigFontMetrics
    {
        /// <summary>The glyph of a character (engine <c>tig_font_glyph_data</c>, 0x535D10): its frame's
        /// width and height, and the pen advance — the frame's hot-x, plus 20 for a tab.</summary>
        void Glyph(char ch, out int width, out int height, out int advance);
    }

    /// <summary>
    /// The engine's text layout (<c>tig/font.c</c>): line breaking, measuring and writing with a bitmap
    /// font, plus the "paragraph into a rectangle" step of the written-item window
    /// (<c>written_ui_draw_paragraph</c>, 0x56C800). A text is the part of a string from
    /// <c>start</c> up to, not including, <c>end</c> — the engine's NUL-terminated string.
    /// </summary>
    public static class TigFontLayout
    {
        /// <summary>Receives every glyph to draw: the character and the top-left corner of its frame.</summary>
        public delegate void GlyphSink(char ch, int x, int y);

        private static char At(string s, int index, int end) => index < end ? s[index] : '\0';

        /// <summary>
        /// One line's length (engine <c>sub_535C40</c>, 0x535C40): the index, counted from
        /// <paramref name="start"/>, of the character the line breaks at — a space or a line feed (not part
        /// of the line), a hyphen (kept on the line) — or the text's length when all of it fits.
        /// −1 when a word is wider than the line and offers no place to break.
        /// <paramref name="width"/> is the line's width in pixels.
        /// </summary>
        public static int LineBreak(ITigFontMetrics font, string s, int start, int end, int maxWidth, out int width)
        {
            width = 0;
            int total = 0, previous = -1, pos = 0;
            while (At(s, start + pos, end) != '\0')
            {
                char ch = s[start + pos];
                if (ch == '\n')
                {
                    previous = pos;
                    width = total;
                    break;
                }

                font.Glyph(ch, out int glyphWidth, out _, out int advance);
                if (ch == ' ')
                {
                    previous = pos;
                    width = total;
                }

                // The last character of the text counts by its picture, the others by their advance.
                int step = At(s, start + pos + 1, end) != '\0' ? advance : glyphWidth;
                if (total + step > maxWidth) break;
                total += advance;
                if (ch == '-')
                {
                    previous = pos;
                    width = total;
                }
                pos++;
            }

            if (At(s, start + pos, end) != '\0')
            {
                if (previous != pos) pos = previous;
            }
            else
            {
                width = total;
            }
            return pos;
        }

        /// <summary>The height of a text wrapped at <paramref name="width"/> pixels (engine
        /// <c>tig_font_measure</c> with a width): the glyph height times the number of lines. An empty
        /// text is one line; a text with an unbreakable over-wide word measures 0.</summary>
        public static int MeasureHeight(ITigFontMetrics font, string s, int start, int end, int width)
        {
            font.Glyph(At(s, start, end), out _, out int glyphHeight, out _);
            int lines = 1, pos = start;
            while (true)
            {
                int length = LineBreak(font, s, pos, end, width, out _);
                if (length == -1) return 0;
                pos += length;
                if (At(s, pos, end) == '\0') break;
                lines++;
                pos++;
            }
            return glyphHeight * lines;
        }

        /// <summary>The size of a text on one line (engine <c>tig_font_measure</c> without a width).</summary>
        public static void MeasureLine(ITigFontMetrics font, string s, out int width, out int height)
        {
            width = 0;
            height = 0;
            s ??= "";
            for (int pos = 0; pos < s.Length; pos++)
            {
                font.Glyph(s[pos], out int glyphWidth, out height, out int advance);
                width += pos + 1 < s.Length ? advance : glyphWidth;
            }
        }

        /// <summary>
        /// Writes a text into a rectangle (engine <c>tig_font_write</c>, 0x535570): line after line from
        /// the rectangle's top, each line as wide as fits, centred lines shifted by half the spare width.
        /// Stops when the next line would not fit, or at a word that cannot be broken. Tabs advance the
        /// pen without a picture; the character a line breaks at is written with its line.
        /// </summary>
        public static void Write(ITigFontMetrics font, string s, int start, int end, int x, int y, int width,
                                 int height, bool centered, GlyphSink sink)
        {
            font.Glyph(' ', out _, out int glyphHeight, out _);
            if (glyphHeight > height) return;
            int pos = start, lineY = y;
            while (true)
            {
                int length = LineBreak(font, s, pos, end, width, out int lineWidth);
                if (length == -1) break;
                int penX = x + (centered ? (width - lineWidth) / 2 : 0);
                for (int i = 0; i <= length; i++)
                {
                    char ch = At(s, pos + i, end);
                    if (ch == '\0') break;
                    if (ch == '\n') continue;
                    font.Glyph(ch, out _, out _, out int advance);
                    if (ch != '\t') sink?.Invoke(ch, penX, lineY);
                    penX += advance;
                }

                lineY += glyphHeight;
                if (At(s, pos + length, end) == '\0') break;
                pos += length + 1;
                if (y + height - lineY < glyphHeight) break;
            }
        }

        /// <summary>
        /// Puts a paragraph into a rectangle (engine <c>written_ui_draw_paragraph</c>). When all of it
        /// fits it is written and <paramref name="offset"/> is its height. Otherwise the longest beginning
        /// that ends before a space or a line feed and still fits is written, <paramref name="offset"/> is
        /// the number of characters taken — the rest, starting AT that space or line feed, goes to the
        /// next rectangle — and the result is false.
        /// </summary>
        public static bool Paragraph(ITigFontMetrics font, string s, int start, int end, int x, int y, int width,
                                     int height, bool centered, GlyphSink sink, out int offset)
        {
            s ??= "";
            end = Math.Min(end, s.Length);
            int textHeight = MeasureHeight(font, s, start, end, width);
            if (textHeight <= height)
            {
                Write(font, s, start, end, x, y, width, height, centered, sink);
                offset = textHeight;
                return true;
            }

            int truncate = 0;
            for (int pos = 0; start + pos < end; pos++)
            {
                char ch = s[start + pos];
                if (ch != ' ' && ch != '\n') continue;
                if (MeasureHeight(font, s, start, start + pos, width) > height) break;
                truncate = pos;
            }
            if (truncate > 0) Write(font, s, start, start + truncate, x, y, width, height, centered, sink);
            offset = truncate;
            return false;
        }
    }
}
