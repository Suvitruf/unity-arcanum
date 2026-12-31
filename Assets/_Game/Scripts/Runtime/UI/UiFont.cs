using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;
using Object = UnityEngine.Object;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// What stands for a font of the original in TextMeshPro: an open font with the original's height of capitals and of
    /// lines, or the original itself, made of the letters in the player's install (<see cref="TigFontAtlas"/>), so none of
    /// it ships with the game. A character the font does not have is drawn with the project's own font. Belongs to the
    /// <see cref="UiSpriteProvider"/> that made it.
    /// </summary>
    public sealed class UiFont : IDisposable
    {
        private static readonly Color ShadowColor = new Color32(10, 10, 10, 255); // tig_font_shadow_color
        // The engine draws every pixel with any ink into the shadow, in full: by area it reaches this much, in pixels,
        // beyond the outline of the letter (measured in the four fonts of the interface: 0.38 to 0.58).
        private const float ShadowReach = 0.4f;

        // An open font is drawn into its picture letter by letter, at this size and with this much room.
        private const int DrawnSize = 64, DrawnRoom = 8, DrawnPicture = 1024;
        private const char NoBreakSpace = '\u00A0';

        // Its letters are wider than the original's. Where the engine cuts what does not fit its frame, a text may get so
        // much smaller instead: enough for three lines in the place of two.
        private const float SmallestShare = 0.78f;
        private readonly bool _isWider;

        public TMP_FontAsset Asset { get; }

        /// <summary>The letters with the shadow of the engine's <c>TIG_FONT_SHADOW</c>, a pixel to the right and down.</summary>
        public Material Shadowed { get; }

        /// <summary>The size at which a pixel of the font is a unit of the 800×600 interface, as in the original.</summary>
        public float Size { get; }

        public UiFont(TigFontAtlas atlas, string name)
        {
            TMP_FontAsset own = TMP_Settings.defaultFontAsset;
            // Capitals of both fonts are of one height at one size, so a borrowed character does not stand out.
            FaceInfo ownFace = own.faceInfo;
            Size = atlas.CapHeight * ownFace.pointSize / ownFace.capLine;

            var picture = new Texture2D(atlas.Width, atlas.Height, TextureFormat.Alpha8, mipChain: false)
            {
                name = name + " Atlas",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            picture.SetPixelData(atlas.Picture, 0);
            picture.Apply(updateMipmaps: false, makeNoLongerReadable: true);

            Asset = ScriptableObject.CreateInstance<TMP_FontAsset>();
            // These have no setters of their own, only the names they are stored under.
            JsonUtility.FromJsonOverwrite("{\"m_Version\":\"1.1.0\",\"m_AtlasWidth\":" + atlas.Width + ",\"m_AtlasHeight\":" + atlas.Height
                + ",\"m_AtlasPadding\":" + TigFontAtlas.Spread + ",\"m_AtlasRenderMode\":" + (int)own.atlasRenderMode + "}", Asset);
            Asset.name = name;
            Asset.atlasPopulationMode = AtlasPopulationMode.Static;
            Asset.atlasTextures = new[] { picture };
            Asset.material = Letters(own.material, picture, name + " Material");
            Asset.fallbackFontAssetTable = new List<TMP_FontAsset> { own };
            Asset.faceInfo = Face(atlas, name);
            foreach (TigFontAtlas.Letter letter in atlas.Letters) Add(letter);
            Asset.ReadFontAssetDefinition();
            Shadowed = Shadow(Letters(own.material, picture, name + " Shadowed"), atlas.Texels, TigFontAtlas.Spread);
        }

        /// <summary>An open font in the place of one of the original's.</summary>
        /// <param name="letters">The font file.</param>
        /// <param name="original">The font it stands for: the heights are taken from it.</param>
        public UiFont(Font letters, TigFont original, string name)
        {
            _isWider = true;
            TMP_FontAsset own = TMP_Settings.defaultFontAsset;
            FaceInfo ownFace = own.faceInfo;
            Size = original.CapHeight * ownFace.pointSize / ownFace.capLine;

            Asset = TMP_FontAsset.CreateFontAsset(letters, DrawnSize, DrawnRoom, GlyphRenderMode.SDFAA, DrawnPicture, DrawnPicture);
            Asset.name = name;
            Asset.fallbackFontAssetTable = new List<TMP_FontAsset> { own };
            FaceInfo face = Asset.faceInfo;
            float texels = face.capLine / original.CapHeight; // for a pixel of the original
            face.scale = face.pointSize / (Size * texels);
            face.ascentLine = original.Ascent * texels;
            face.descentLine = (original.Ascent - original.LineHeight) * texels;
            face.lineHeight = original.LineHeight * texels;
            Asset.faceInfo = face;
            Asset.material.SetFloat(ShaderUtilities.ID_WeightBold, 0f); // the font is bold as it is, and Apply drops Bold
            // Everything the original's has at once, behind the loading screen; another letter is drawn when it is asked for.
            Asset.TryAddCharacters(string.Concat(original.Characters));
            Widen(' ', original, texels);
            Widen(NoBreakSpace, original, texels);
            Shadowed = Shadow(new Material(Asset.material) { name = name + " Shadowed" }, texels, DrawnRoom + 1);
        }

        // Words stand at least as far apart as in the original: the space of Alegreya Sans is 2 pixels wide, there it is 3.
        private void Widen(char space, TigFont original, float texels)
        {
            if (!Asset.characterLookupTable.TryGetValue(space, out TMP_Character character)) return;
            original.Glyph(' ', out _, out _, out int advance);
            GlyphMetrics metrics = character.glyph.metrics;
            metrics.horizontalAdvance = Mathf.Max(metrics.horizontalAdvance, advance * texels);
            character.glyph.metrics = metrics;
        }

        private static Material Shadow(Material letters, float texels, int spread)
        {
            letters.EnableKeyword(ShaderUtilities.Keyword_Outline); // without a width: a build has the shadow only with it
            letters.EnableKeyword(ShaderUtilities.Keyword_Underlay);
            letters.SetFloat(ShaderUtilities.ID_OutlineWidth, 0f);
            letters.SetColor(ShaderUtilities.ID_UnderlayColor, ShadowColor);
            float pixel = texels / (spread - 1); // in the shader's units
            letters.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, pixel);
            letters.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -pixel);
            letters.SetFloat(ShaderUtilities.ID_UnderlayDilate, ShadowReach * pixel);
            ShaderUtilities.UpdateShaderRatios(letters);
            return letters;
        }

        private FaceInfo Face(TigFontAtlas atlas, string name)
        {
            int texels = atlas.Texels;
            // Lines are drawn with the picture of '_', stretched to their thickness: at its own height it stays as it is.
            // The engine's are a pixel thick, under the base line and halfway down to it (font.c, 0x535850).
            int rule = texels;
            foreach (TigFontAtlas.Letter letter in atlas.Letters)
            {
                if (letter.Character == '_') rule = Math.Max(texels, letter.Height);
            }
            return new FaceInfo
            {
                familyName = name,
                styleName = "Regular",
                pointSize = Size * texels,
                scale = 1f,
                lineHeight = atlas.LineHeight * texels,
                ascentLine = atlas.Ascent * texels,
                capLine = atlas.CapHeight * texels,
                meanLine = atlas.CapHeight * texels * 0.7f,
                baseline = 0f,
                descentLine = (atlas.Ascent - atlas.LineHeight) * texels,
                superscriptOffset = atlas.Ascent * texels,
                superscriptSize = 0.5f,
                subscriptOffset = (atlas.Ascent - atlas.LineHeight) * texels,
                subscriptSize = 0.5f,
                underlineOffset = (rule - texels) / 2f,
                underlineThickness = rule,
                strikethroughOffset = (atlas.Ascent - atlas.Ascent / 2) * texels + (rule - texels) / 2f,
                strikethroughThickness = rule,
                tabWidth = atlas.LineHeight * texels,
            };
        }

        private void Add(TigFontAtlas.Letter letter)
        {
            var glyph = new Glyph(letter.Character, new GlyphMetrics(letter.Width, letter.Height, letter.Left, letter.Top, letter.Advance),
                new GlyphRect(letter.X, letter.Y, letter.Width, letter.Height), 1f, 0);
            Asset.glyphTable.Add(glyph);
            Asset.characterTable.Add(new TMP_Character(letter.Character, Asset, glyph));
        }

        private static Material Letters(Material own, Texture picture, string name)
        {
            ShaderUtilities.GetShaderPropertyIDs();
            var letters = new Material(own) { name = name };
            letters.SetTexture(ShaderUtilities.ID_MainTex, picture);
            letters.SetFloat(ShaderUtilities.ID_TextureWidth, picture.width);
            letters.SetFloat(ShaderUtilities.ID_TextureHeight, picture.height);
            letters.SetFloat(ShaderUtilities.ID_GradientScale, TigFontAtlas.Spread);
            letters.SetFloat(ShaderUtilities.ID_WeightBold, 0f); // it would take room from the shadow, and Apply drops Bold
            return letters;
        }

        /// <summary>Gives a text this font at the size of the original; a text that shrinks to fit starts from it.
        /// Bold belongs to the font the text was laid out with.</summary>
        public void Apply(TMP_Text text, bool isShadowed)
        {
            text.font = Asset;
            if (isShadowed) text.fontSharedMaterial = Shadowed;
            text.fontSize = Size;
            if (_isWider && text.overflowMode == TextOverflowModes.Truncate && !text.enableAutoSizing)
            {
                text.enableAutoSizing = true;
                text.fontSizeMin = Size * SmallestShare;
            }
            if (text.enableAutoSizing) text.fontSizeMax = Size;
            text.fontStyle &= ~FontStyles.Bold;
        }

        public void Dispose()
        {
            Destroy(Shadowed);
            Destroy(Asset); // with its picture and its material
        }

        private static void Destroy(Object made)
        {
            if (!made) return;
            if (Application.isPlaying) Object.Destroy(made);
            else Object.DestroyImmediate(made); // a test
        }
    }
}
