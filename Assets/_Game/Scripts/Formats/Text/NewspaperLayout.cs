namespace Arcanum.Formats.Text
{
    /// <summary>
    /// The page of a newspaper as the engine composes it (<c>written_ui_refresh</c>, 0x56C050, the
    /// NEWSPAPER branch), in the coordinates of the 800×400 written-item window. Six fixed masthead
    /// elements; the headline (mes entry <c>start</c>) in its own rectangle; then the article (entries
    /// <c>start+1 … start+9</c>, one paragraph each, each naming its font and alignment) poured through
    /// four columns, and whatever room is left filled with the stock articles at keys 10 and up.
    /// </summary>
    public static class NewspaperLayout
    {
        /// <summary>Resolves an interface art number to a font; null when the art is missing.</summary>
        public delegate ITigFontMetrics FontSource(int artNum);

        /// <summary>Receives every glyph of the page: font art number, character, frame top-left.</summary>
        public delegate void GlyphSink(int font, char ch, int x, int y);

        public enum Align { Left, Center, Right }

        public readonly struct Element
        {
            public readonly int Font, Key, X, Y;
            public readonly Align Align;

            public Element(int font, int key, int x, int y, Align align)
            {
                Font = font;
                Key = key;
                X = x;
                Y = y;
                Align = align;
            }
        }

        public readonly struct Box
        {
            public readonly int X, Y, Width, Height;

            public Box(int x, int y, int width, int height)
            {
                X = x;
                Y = y;
                Width = width;
                Height = height;
            }
        }

        public const int FirstFiller = 10, LastFiller = 999;

        private const int MaxFillerParagraphs = 512;

        /// <summary>The Tarantian's masthead (table 0x5CA638): "EXTRA!" twice, the title, the price
        /// twice and the motto.</summary>
        public static readonly Element[] Tarantian =
        {
            new Element(485, 0, 216, 44, Align.Center), new Element(484, 1, 453, 41, Align.Center),
            new Element(485, 0, 689, 44, Align.Center), new Element(482, 2, 194, 76, Align.Left),
            new Element(482, 3, 449, 76, Align.Center), new Element(482, 2, 712, 76, Align.Right),
        };

        /// <summary>The Vendigroth Times' masthead (table 0x5CA6B0): another title font and motto.</summary>
        public static readonly Element[] Vendigroth =
        {
            new Element(485, 0, 216, 44, Align.Center), new Element(815, 4, 453, 41, Align.Center),
            new Element(485, 0, 689, 44, Align.Center), new Element(482, 2, 194, 76, Align.Left),
            new Element(482, 5, 449, 76, Align.Center), new Element(482, 2, 712, 76, Align.Right),
        };

        /// <summary>The headline rectangle, then the four columns in filling order (table 0x5CA728).</summary>
        public static readonly Box[] Rects =
        {
            new Box(186, 97, 255, 90), new Box(188, 196, 120, 175), new Box(328, 196, 120, 175),
            new Box(460, 103, 120, 270), new Box(592, 103, 120, 270),
        };

        public static void Draw(MesFile mes, int start, bool vendigroth, FontSource fonts, GlyphSink sink)
        {
            if (mes == null || fonts == null) return;
            foreach (Element element in vendigroth ? Vendigroth : Tarantian)
                DrawElement(Text(mes, element.Key), element, fonts, sink);

            string headline = Text(mes, start);
            if (headline != null)
            {
                string body = WrittenText.ParsePrefix(headline, out int font, out bool centered);
                DrawParagraph(body, 0, font, centered, Rects[0], fonts, sink, out _);
            }

            string raw = Text(mes, start + 1);
            if (raw == null) return; // no article: no fillers either

            int column = 1;
            Box rect = Rects[column];
            int key = start + 1;
            while (true)
            {
                if (!Pour(raw, ref column, ref rect, fonts, sink)) return;
                key++;
                if (key >= start + WrittenText.MaxEntries) break;
                raw = Text(mes, key);
                if (raw == null) break;
            }

            // The stock articles: always the same ones for a given paper, cycling until the page is full.
            int fillers = mes.CountInRange(FirstFiller, LastFiller);
            key = WrittenText.FirstFillerKey(start, fillers);
            raw = Text(mes, key);
            // The engine loops until the last column overflows; the cap only guards against text that
            // takes no room at all (an unbreakable word measures 0).
            for (int guard = 0; raw != null && guard < MaxFillerParagraphs; guard++)
            {
                if (!Pour(raw, ref column, ref rect, fonts, sink)) return;
                key++;
                if (key >= fillers + FirstFiller) key = FirstFiller;
                raw = Text(mes, key);
            }
        }

        // One paragraph through the columns from the current rectangle on; false when the page is full.
        private static bool Pour(string raw, ref int column, ref Box rect, FontSource fonts, GlyphSink sink)
        {
            string body = WrittenText.ParsePrefix(raw, out int font, out bool centered);
            if (fonts(font) == null) return false; // the art is missing: stop rather than spin
            int from = 0, offset;
            int guard = body.Length + Rects.Length + 1; // a missing font makes no progress
            while (!DrawParagraph(body, from, font, centered, rect, fonts, sink, out offset))
            {
                column++;
                if (column >= Rects.Length || guard-- <= 0) return false;
                rect = Rects[column];
                from += offset;
            }
            rect = new Box(rect.X, rect.Y + offset, rect.Width, rect.Height - offset);
            return true;
        }

        private static bool DrawParagraph(string body, int from, int fontNum, bool centered, Box rect,
                                          FontSource fonts, GlyphSink sink, out int offset)
        {
            offset = 0;
            ITigFontMetrics font = fonts(fontNum);
            if (font == null) return true;
            return TigFontLayout.Paragraph(font, body, from, body.Length, rect.X, rect.Y, rect.Width, rect.Height,
                centered, (ch, x, y) => sink?.Invoke(fontNum, ch, x, y), out offset);
        }

        // written_ui_draw_element (0x56C630): one line, placed by its measured width.
        private static void DrawElement(string text, Element element, FontSource fonts, GlyphSink sink)
        {
            ITigFontMetrics font = fonts(element.Font);
            if (font == null || string.IsNullOrEmpty(text)) return;
            TigFontLayout.MeasureLine(font, text, out int width, out int height);
            int x = element.Align == Align.Center ? element.X - width / 2
                : element.Align == Align.Right ? element.X - width : element.X;
            TigFontLayout.Write(font, text, 0, text.Length, x, element.Y, width, height, false,
                (ch, gx, gy) => sink?.Invoke(element.Font, ch, gx, gy));
        }

        // The engine reads message files in text mode: it never sees a carriage return.
        private static string Text(MesFile mes, int key)
        {
            string text = mes.Get(key);
            return text != null && text.IndexOf('\r') >= 0 ? text.Replace("\r", string.Empty) : text;
        }
    }
}
