using System;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Arcanum.Runtime.World
{
    /// <summary>What the pictures of the world are drawn with. Each material takes the light in a way of its own; the
    /// shaders read it from what <see cref="WorldLight"/> lays down. See <c>documentation_unity/lighting.md</c>.</summary>
    public sealed class WorldMaterials : IDisposable
    {
        private const uint OfDontLight = 0x100000; // OF_DONTLIGHT: drawn in its own colours
        private const uint TranslucentArt = 0x100; // of an effect (tig_art_eye_candy_id_translucency_get)

        private static readonly int RuleId = Shader.PropertyToID("_Rule"), GreyId = Shader.PropertyToID("_Grey"), PlaceId = Shader.PropertyToID("_Place"), FromTileId = Shader.PropertyToID("_FromTile");
        private static readonly int OverId = Shader.PropertyToID("_Over"), BehindId = Shader.PropertyToID("_Behind");

        private readonly Material[] _walls = new Material[4], _doors = new Material[4];

        /// <summary>Lit at the feet, as nearly everything is.</summary>
        public Material AtFeet { get; private set; }

        /// <summary>The same for who was turned to stone.</summary>
        public Material Stone { get; private set; }

        /// <summary>Lit at the feet; throws a shadow by the sun and takes none.</summary>
        public Material Unshaded { get; private set; }

        /// <summary>Lies on the ground, and the shade with it.</summary>
        public Material Flat { get; private set; }

        /// <summary>Not lit. The shadow of a creature by a lamp is laid with it too.</summary>
        public Material OwnColors { get; private set; }

        /// <summary>Added to what is behind it: flames, the halos of lamps, ghosts.</summary>
        public Material Additive { get; private set; }

        /// <summary>The same in the light at the feet: who is frozen.</summary>
        public Material Frozen { get; private set; }

        /// <summary>Multiplied with what is behind it: smoke, the tracks of the secret passages.</summary>
        public Material Darkening { get; private set; }

        public Material Roof { get; private set; }

        public Material Terrain { get; private set; }

        /// <summary>The shipped picture of a creature's shadow: taken away from the ground.</summary>
        public Material Shadow { get; private set; }

        /// <summary>The figure of a creature laid on the ground by the sun.</summary>
        public Material SunShadow { get; private set; }

        /// <summary>The shaders are there once the game starts.</summary>
        public void Create()
        {
            Shader sprite = Shader.Find("Arcanum/WorldSprite");
            AtFeet = new Material(sprite) { name = "World: light at the feet" };
            Stone = new Material(sprite) { name = "World: turned to stone" };
            Stone.SetFloat(GreyId, 1f);
            Unshaded = Rule("World: throws a shadow, takes none", 1f);
            Flat = new Material(sprite) { name = "World: lies on the ground" };
            Flat.SetVector(RuleId, new Vector4(1f, 0f, 2f, 0f));
            OwnColors = Rule("World: own colours", 0f);
            Additive = Blended("World: added", 0f, BlendMode.SrcAlpha, BlendMode.One);
            Frozen = Blended("World: frozen", 1f, BlendMode.SrcAlpha, BlendMode.One);
            Darkening = Blended("World: multiplied", 0f, BlendMode.DstColor, BlendMode.OneMinusSrcAlpha);
            Roof = Rule("World: roofs", 2f);
            for (int i = 0; i < 4; i++)
            {
                _walls[i] = Rule("World: wall " + i * 2, 3f, i * 2);

                // sub_4DC210: a door is lit at the middle of the edge it stands on. For two of the four that is
                // a point of the next tile, whose kind then counts.
                int rotation = i * 2 + 1;
                Vector2Int next = rotation == 3 || rotation == 5 ? IsoProjection.DirDelta[rotation] : Vector2Int.zero;
                float x = 40 * (next.y - next.x) + (rotation == 1 || rotation == 5 ? 20 : -20), y = 20 * (next.y + next.x) - 10;
                _doors[i] = Rule("World: door " + rotation, 1f);
                _doors[i].SetFloat(FromTileId, 1f);
                _doors[i].SetVector(PlaceId, new Vector4(x, y, next.x, next.y));
            }

            Terrain = new Material(Shader.Find("Arcanum/WorldTerrain")) { name = "World: ground" };
            Shadow = new Material(Shader.Find("Arcanum/WorldShadow")) { name = "World: shadows" };
            SunShadow = new Material(Shader.Find("Arcanum/WorldSunShadow")) { name = "World: shadows of creatures by the sun" };

            Material Rule(string name, float rule, float rotation = 0f)
            {
                var material = new Material(sprite) { name = name };
                material.SetVector(RuleId, new Vector4(rule, rotation, 0f, 0f));
                return material;
            }

            Material Blended(string name, float rule, BlendMode over, BlendMode behind)
            {
                Material material = Rule(name, rule);
                material.SetFloat(OverId, (float)over);
                material.SetFloat(BehindId, (float)behind);
                return material;
            }
        }

        /// <summary>What an object is drawn with (<c>object_setup_blit</c>, 0x443170). A wall and a door take their light in
        /// ways of their own.</summary>
        internal Material Of(WorldObject body)
        {
            if (body.IsFrozen) return Frozen;
            if ((body.BlitFlags & WorldObject.Shines) != 0) return Additive;
            if ((body.BlitFlags & WorldObject.Darkens) != 0) return Darkening;
            if (ArtId.Type(body.ArtId) == ArtId.TypeEyeCandy && (body.ArtId & TranslucentArt) != 0) return Additive;
            if ((body.BlitFlags & WorldObject.SeenThrough) != 0 || (body.ObjectFlags & OfDontLight) != 0) return OwnColors;
            int rotation = (int)(body.ArtId >> 11) & 7;
            return body.Type switch
            {
                ObjectType.Wall => _walls[rotation / 2],
                ObjectType.Portal => _doors[rotation / 2],
                _ => body.IsStone ? Stone : AtFeet,
            };
        }

        /// <summary>Whether it is one of those that light a thing at its feet and leave it its colours.</summary>
        internal bool IsForStanding(Material material)
            => ReferenceEquals(material, AtFeet) || ReferenceEquals(material, Unshaded) || ReferenceEquals(material, Flat);

        public void Dispose()
        {
            foreach (Material material in _walls) Drop(material);
            foreach (Material material in _doors) Drop(material);
            Drop(AtFeet);
            Drop(Stone);
            Drop(Unshaded);
            Drop(Flat);
            Drop(OwnColors);
            Drop(Additive);
            Drop(Frozen);
            Drop(Darkening);
            Drop(Roof);
            Drop(Terrain);
            Drop(Shadow);
            Drop(SunShadow);
        }

        private static void Drop(Material material)
        {
            if (!material) return;
            if (Application.isPlaying) Object.Destroy(material);
            else Object.DestroyImmediate(material); // a test
        }
    }
}
