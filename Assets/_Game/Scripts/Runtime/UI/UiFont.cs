using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using Object = UnityEngine.Object;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// A font of the original for TextMeshPro, made of the letters in the player's install
    /// (<see cref="TigFontAtlas"/>), so none of it ships with the game. A character the font does not have is drawn
    /// with the project's own font. Belongs to the <see cref="UiSpriteProvider"/> that made it.
    /// </summary>
    public sealed class UiFont : IDisposable
    {
        private static readonly Color ShadowColor = new Color32(10, 10, 10, 255); // tig_font_shadow_color
        // The engine draws every pixel with any ink into the shadow, in full: by area it reaches this much, in pixels,
        // beyond the outline of the letter (measured in the four fonts of the interface: 0.38 to 0.58).
        private const float ShadowReach = 0.4f;

        // The Windows code page's punctuation, 0x80 to 0x9F, for texts of our own that name it by its Unicode number.
        private const string Punctuation = "\0\0\u201A\0\u201E\u2026\u2020\u2021\0\u2030\0\u2039\0\0\0\0\0\u2018\u2019\u201C\u201D\u2022\u2013\u2014\0\u2122\0\u203A\0\0\0\0";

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

            Shadowed = Letters(own.material, picture, name + " Shadowed");
            Shadowed.EnableKeyword(ShaderUtilities.Keyword_Outline); // without a width: a build has the shadow only with it
            Shadowed.EnableKeyword(ShaderUtilities.Keyword_Underlay);
            Shadowed.SetFloat(ShaderUtilities.ID_OutlineWidth, 0f);
            Shadowed.SetColor(ShaderUtilities.ID_UnderlayColor, ShadowColor);
            float pixel = atlas.Texels / (float)(TigFontAtlas.Spread - 1); // in the shader's units
            Shadowed.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, pixel);
            Shadowed.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -pixel);
            Shadowed.SetFloat(ShaderUtilities.ID_UnderlayDilate, ShadowReach * pixel);
            ShaderUtilities.UpdateShaderRatios(Shadowed);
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
            int mark = letter.Character - 0x80;
            if (mark >= 0 && mark < Punctuation.Length && Punctuation[mark] != '\0' && letter.Width > 0)
                Asset.characterTable.Add(new TMP_Character(Punctuation[mark], Asset, glyph));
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
