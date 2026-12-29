using System;
using System.IO;
using System.Text;

namespace SignBuilder.Core
{
    /// <summary>
    /// What a theme needs to know about a TTF or OTF file: its name, and the "scale" and "offset" that make a text height
    /// mean the height of its capitals (the same numbers as ThemeTemplate/tools/font_metrics.py).
    /// </summary>
    public sealed class FontMetrics
    {
        public string Name;
        /// <summary>Font size per letter height: units per em / cap height.</summary>
        public double Scale;
        /// <summary>How far to move the text so its capitals' top is at the top of the box, × the letter height.</summary>
        public double Offset;

        private readonly byte[] m_Data;

        private FontMetrics(byte[] data) => m_Data = data;

        public static FontMetrics Read(string path)
        {
            var font = new FontMetrics(File.ReadAllBytes(path));
            font.Parse();
            if (string.IsNullOrEmpty(font.Name)) font.Name = Path.GetFileNameWithoutExtension(path);
            return font;
        }

        private int U16(int at) => (m_Data[at] << 8) | m_Data[at + 1];
        private int S16(int at) => (short)U16(at);
        private int U32(int at) => (m_Data[at] << 24) | (m_Data[at + 1] << 16) | (m_Data[at + 2] << 8) | m_Data[at + 3];

        private int Table(string tag)
        {
            var count = U16(4);
            for (var i = 0; i < count; i++)
            {
                var record = 12 + i * 16;
                if (Encoding.ASCII.GetString(m_Data, record, 4) == tag) return U32(record + 8);
            }
            return -1;
        }

        private void Parse()
        {
            // TrueType (1.0 or "true") or CFF ("OTTO") outlines; collections and web fonts are something else.
            var kind = m_Data.Length < 12 ? 0 : U32(0);
            if (kind != 0x00010000 && kind != 0x74727565 && kind != 0x4F54544F) throw new InvalidDataException("not a TTF or OTF font");
            int head = Table("head"), hhea = Table("hhea"), os2 = Table("OS/2");
            if (head < 0 || hhea < 0) throw new InvalidDataException("the font has no head or hhea table");
            double em = U16(head + 18);
            // Gameface (like browsers) places text with the hhea ascent and descent.
            double ascent = S16(hhea + 4), descent = -S16(hhea + 6);
            // The capitals' bottom and top: as drawn (some fonts raise their letters, or state a wrong height), then as stated.
            // A font of numbers has no H.
            if (!Extent(head, 'H', out var bottom, out var top) && !Extent(head, '1', out bottom, out top))
            {
                double stated = os2 >= 0 && U16(os2) >= 2 ? S16(os2 + 88) : 0;
                (bottom, top) = (0, stated > 0 ? stated : em * 0.7);
            }
            var scale = em / (top - bottom);
            var baseline = (1 - (ascent + descent) / em * scale) / 2 + ascent / em * scale;
            Scale = Math.Round(scale, 4);
            Offset = Math.Round(top / em * scale - baseline, 4);
            Name = FullName();
        }

        /// <summary>Where a character is drawn, from its bottom to its top (TrueType outlines only).</summary>
        private bool Extent(int head, char c, out double bottom, out double top)
        {
            bottom = top = 0;
            int loca = Table("loca"), glyf = Table("glyf"), glyph = GlyphOf(c);
            if (loca < 0 || glyf < 0 || glyph <= 0) return false;
            int At(int g) => U16(head + 50) == 0 ? U16(loca + g * 2) * 2 : U32(loca + g * 4);
            // No outline: an empty glyph.
            if (At(glyph + 1) <= At(glyph)) return false;
            bottom = S16(glyf + At(glyph) + 4);
            top = S16(glyf + At(glyph) + 8);
            return top > bottom;
        }

        private int GlyphOf(int c)
        {
            var cmap = Table("cmap");
            if (cmap < 0) return 0;
            for (var i = 0; i < U16(cmap + 2); i++)
            {
                var table = cmap + U32(cmap + 4 + i * 8 + 4);
                if (U16(table) != 4) continue;
                var segments = U16(table + 6) / 2;
                int ends = table + 14, starts = ends + segments * 2 + 2, deltas = starts + segments * 2, ranges = deltas + segments * 2;
                for (var s = 0; s < segments; s++)
                {
                    if (c > U16(ends + s * 2)) continue;
                    var start = U16(starts + s * 2);
                    if (c < start) break;
                    var range = U16(ranges + s * 2);
                    var delta = U16(deltas + s * 2);
                    if (range == 0) return (c + delta) & 0xFFFF;
                    var glyph = U16(ranges + s * 2 + range + (c - start) * 2);
                    return glyph == 0 ? 0 : (glyph + delta) & 0xFFFF;
                }
            }
            return 0;
        }

        /// <summary>The font's full name ("Overpass Bold"), from its name table: the English Windows entry if it has one.</summary>
        private string FullName()
        {
            var table = Table("name");
            if (table < 0) return null;
            var strings = table + U16(table + 4);
            string found = null;
            for (var i = 0; i < U16(table + 2); i++)
            {
                var record = table + 6 + i * 12;
                if (U16(record + 6) != 4) continue;
                var platform = U16(record);
                int length = U16(record + 8), at = strings + U16(record + 10);
                if (at + length > m_Data.Length) continue;
                var text = (platform == 1 ? Encoding.ASCII : Encoding.BigEndianUnicode).GetString(m_Data, at, length).Trim('\0', ' ');
                if (text.Length == 0) continue;
                if (platform == 3 && U16(record + 4) == 0x409) return text;
                if (found == null || platform == 3) found = text;
            }
            return found;
        }
    }
}
