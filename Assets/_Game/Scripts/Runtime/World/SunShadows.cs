using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Unity.Profiling;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>The shadows of houses, trees and posts by the sun, for the option
    /// <c>GameplaySettings.ProjectedShadows</c>; the original has none. Lives as long as a session. See
    /// <c>documentation_unity/lighting.md</c>.</summary>
    public sealed class SunShadows : IDisposable
    {
        private const float PixelsPerUnit = ArcanumSectorDemo.PixelsPerUnit;
        private const string SunShadowsKeyword = "ARC_SUN_SHADOWS";
        private const int FarthestShadow = 640; // pixels: the highest pictures of the data have 550

        // What the full shade leaves of the light of the sky: less of the yellow of the sun, more of the blue above.
        private static readonly Vector4 Shade = new Vector4(0.56f, 0.60f, 0.70f, 1f);
        private static readonly int SunShadeId = Shader.PropertyToID("_ArcSunShade");
        private static readonly ProfilerMarker SunMaskMarker = new ProfilerMarker("Arcanum.Sector.SunMask");
        private static readonly ProfilerMarker SunMeshMarker = new ProfilerMarker("Arcanum.Sector.SunMesh");

        private readonly Dictionary<Vector2Int, SectorShadows> _sectors = new Dictionary<Vector2Int, SectorShadows>();
        private readonly Dictionary<Sprite, StandingPicture> _pictures = new Dictionary<Sprite, StandingPicture>();
        private readonly List<SectorShadows> _inView = new List<SectorShadows>(); // those in the mask
        private readonly List<WorldObject> _fixtures = new List<WorldObject>();
        private readonly List<StandingPicture.Corner> _corners = new List<StandingPicture.Corner>();
        private readonly ILitWorld _world;
        private readonly WorldLight _light;
        private readonly WorldMaterials _materials;
        private SunShadowMask _mask;
        private bool _isMaskStale; // one of them is gone with its sector

        internal SunShadows(ILitWorld world, WorldLight light, WorldMaterials materials)
        {
            _world = world;
            _light = light;
            _materials = materials;
        }

        /// <summary>The option.</summary>
        public bool IsWanted => _world.Gameplay.ProjectedShadows;

        /// <summary>0 while the sun throws no shadows: at night, under a sky without a sun, without the option.</summary>
        public float Strength { get; private set; }

        /// <summary><see cref="SunShadow.Shift"/> of the shadows on the ground now.</summary>
        public Vector2 Shift => _mask != null ? _mask.Shift : Vector2.zero;

        public bool IsInSun(Vector3 at) => Strength > 0f && _world.IsOutdoors(IsoProjection.WorldToTile(at, PixelsPerUnit));

        /// <summary>A sky with a sun is far brighter at noon than at midnight. The mines, the Void and the maps with
        /// one light for the whole day have none.</summary>
        internal static bool HasSun(Color32[,] scheme)
            => scheme != null && RouteLighting.Grayscale(scheme[12, 0]) > 2 * RouteLighting.Grayscale(scheme[0, 0]);

        /// <summary>Lays them for the views that <see cref="WorldLight.Lay"/> has found.</summary>
        public void Lay()
        {
            RectInt view = _light.Views[0];
            SunShadow sun = IsWanted && _light.IsReady && _world.Clock && view.width > 0 && HasSun(_light.SchemeNow())
                ? SunShadow.At(_world.Clock.Hour) : default;
            if (sun.Strength > 0f) LayFor(view, sun.Shift);
            Show(sun.Strength);
        }

        private void Show(float strength)
        {
            if (strength == Strength) return;
            if (strength > 0f) Shader.SetGlobalVector(SunShadeId, Vector4.Lerp(Vector4.one, Shade, strength));
            if (strength <= 0f) Shader.DisableKeyword(SunShadowsKeyword);
            else if (Strength <= 0f) Shader.EnableKeyword(SunShadowsKeyword);
            Strength = strength;
        }

        private void LayFor(RectInt view, Vector2 shift)
        {
            _mask ??= new SunShadowMask();
            for (int i = 1; i < _light.Views.Count; i++) // the local map, if it shows the same place
            {
                RectInt both = WorldLight.Join(view, _light.Views[i]);
                if (SunShadowMask.IsFine(both)) view = both;
            }

            if (_mask.Shapes.IsLost) DropAll();
            bool isCovered = _mask.Covers(view);
            if (!isCovered) _mask.Cover(view);
            bool isChanged = BuildSectors(_mask.Area);
            if (isCovered && !isChanged && !_isMaskStale && _mask.IsLaidFor(shift)) return;

            using ProfilerMarker.AutoScope sample = SunMaskMarker.Auto();
            _isMaskStale = false;
            _inView.Clear();
            foreach (KeyValuePair<Vector2Int, SectorShadows> sector in _sectors)
                if (IsNear(sector.Key, _mask.Area)) _inView.Add(sector.Value);
            _mask.Draw(shift, _inView);
        }

        // True if a sector near the area was new or had changed.
        private bool BuildSectors(RectInt area)
        {
            bool isChanged = BuildStaleSectors(area);
            if (!isChanged || !_mask.Shapes.IsFull) return isChanged;

            // The shapes of the places left behind have taken all the room.
            DropAll();
            return BuildStaleSectors(area);
        }

        private bool BuildStaleSectors(RectInt area)
        {
            bool isChanged = false;
            foreach (SectorHandle handle in _world.Map.Sectors.Values)
            {
                Vector2Int sector = handle.Sector;
                if (!_world.Map.State.IsSectorLoaded(sector) || !IsNear(sector, area)) continue;
                int revision = _world.Map.State.FixtureRevision(sector);
                if (!_sectors.TryGetValue(sector, out SectorShadows shadows)) _sectors.Add(sector, shadows = new SectorShadows());
                else if (shadows.Revision == revision) continue;
                using ProfilerMarker.AutoScope sample = SunMeshMarker.Auto();
                Collect(handle);
                shadows.Build(_corners, revision);
                isChanged = true;
            }

            return isChanged;
        }

        // A sector is a rectangle of tiles, the area one of the picture. They lie apart if they do so along the sides
        // of either.
        private static bool IsNear(Vector2Int sector, RectInt area)
        {
            int left = area.xMin - FarthestShadow, right = area.xMax + FarthestShadow, top = area.yMin - FarthestShadow, bottom = area.yMax;
            int x = sector.x * WorldState.SectorSize, y = sector.y * WorldState.SectorSize, span = WorldState.SectorSize;
            return 40 * (y - x - span) < right && 40 * (y - x + span) > left && 20 * (y + x - 1) < bottom && 20 * (y + x + 2 * span - 1) > top
                && 80 * x - 40 < 2 * bottom - left && 80 * (x + span) - 40 > 2 * top - right
                && 80 * y - 40 < 2 * bottom + right && 80 * (y + span) - 40 > 2 * top + left;
        }

        // Into _corners.
        private void Collect(SectorHandle handle)
        {
            ShadowShapes shapes = _mask.Shapes;
            _corners.Clear();
            _world.Map.State.CollectFixtures(handle.Sector, _fixtures);
            foreach (WorldObject body in _fixtures)
            {
                SpriteRenderer view = body.View;
                Sprite sprite = view ? view.sprite : null;
                if (!sprite) continue;
                bool isSeen = !body.Off && view.enabled;
                if (body.Type is ObjectType.Wall or ObjectType.Portal)
                {
                    if (!isSeen || !shapes.TryPlace(sprite, out Rect shape)) continue;
                    StandingPicture.WallFoot(body.Tile, (int)(body.ArtId >> 11) & 6, out float atZero, out float slope);
                    PictureOf(sprite).Stand(WorldLight.ScreenPixel(view.transform.position), view.flipX, atZero, slope, shape, _corners);
                }
                else if (_world.IsOutdoors(body.Tile))
                {
                    StandingPicture picture = PictureOf(sprite);
                    if (!TakeShade(body, picture) || !isSeen || !picture.IsTall || body.IsFlat) continue;
                    if (view.TryGetComponent(out SpriteFrameAnimator _) || !shapes.TryPlace(sprite, out Rect shape)) continue; // a flame moves
                    Vector2Int foot = WorldLight.ScreenPixel(view.transform.position + body.PictureShift);
                    picture.Stand(foot, view.flipX, foot.y, 0f, shape, _corners);
                }
            }

            _fixtures.Clear();
            foreach (Roof roof in handle.Roofs)
            {
                Sprite sprite = roof.View.sprite;
                if (shapes.TryPlace(sprite, out Rect shape))
                    PictureOf(sprite).Lie(WorldLight.ScreenPixel(roof.View.transform.position), Roof.Height, shape, _corners);
            }
        }

        // How the shade falls on a thing. What throws a shadow stays as it is drawn, as the walls do, and so does what
        // hangs on them. False for a thing that shines by itself.
        private bool TakeShade(WorldObject body, StandingPicture picture)
        {
            Material material = body.View.sharedMaterial;
            if (ReferenceEquals(material, _materials.Stone)) return true;
            if (!_materials.IsForStanding(material)) return false;
            Material wanted = body.IsFlat ? _materials.Flat : picture.IsTall || picture.IsHanging ? _materials.Unshaded : _materials.AtFeet;
            if (!ReferenceEquals(material, wanted)) body.View.sharedMaterial = wanted;
            return true;
        }

        private StandingPicture PictureOf(Sprite sprite)
        {
            if (!_pictures.TryGetValue(sprite, out StandingPicture picture))
                _pictures.Add(sprite, picture = new StandingPicture(sprite.rect.size, sprite.pivot));
            return picture;
        }

        /// <summary>A sector goes, and its shadows with it.</summary>
        public void Drop(Vector2Int sector)
        {
            if (!_sectors.Remove(sector, out SectorShadows shadows)) return;
            if (_inView.Remove(shadows)) _isMaskStale = true;
            shadows.Dispose();
            if (_sectors.Count > 0) return;
            _mask.Shapes.Clear(); // another map
            _pictures.Clear();
        }

        private void DropAll()
        {
            foreach (SectorShadows shadows in _sectors.Values) shadows.Dispose();
            _sectors.Clear();
            _inView.Clear();
            _mask?.Shapes.Clear();
        }

        public void Dispose()
        {
            Show(0f);
            DropAll();
            _pictures.Clear();
            _mask?.Dispose();
            _mask = null;
        }

        /// <summary>For the play-throughs: how strong they are, how many pictures throw one near the view, and the size of the
        /// mask.</summary>
        public string Describe()
        {
            int pictures = 0;
            foreach (SectorShadows shadows in _inView) pictures += shadows.Count;
            return Strength > 0f ? $"sun={Strength:0.00} throwing={pictures} mask={_mask.Texture.width}x{_mask.Texture.height}" : "sun=0 throwing=0 mask=none";
        }

        /// <summary>For the play-throughs: the shade of the sun on the ground in the middle of a tile, in hundredths,
        /// and the height of what throws it.</summary>
        public string DescribeShade(Vector2Int tile)
        {
            if (Strength <= 0f) return "no sun";
            var pixel = new Vector2Int(40 * (tile.y - tile.x), 20 * (tile.y + tile.x));
            RectInt area = _mask.Area;
            if (!area.Contains(pixel)) return "out of view";
            RenderTexture mask = _mask.Texture;
            int across = (pixel.x - area.xMin) * mask.width / area.width, down = (pixel.y - area.yMin) * mask.height / area.height;
            var request = UnityEngine.Rendering.AsyncGPUReadback.Request(mask, 0, across, 1, down, 1, 0, 1);
            request.WaitForCompletion();
            Unity.Collections.NativeArray<byte> read = request.GetData<byte>();
            float taken = read[0] / 255f;
            return $"shade={(_world.IsOutdoors(tile) ? Mathf.RoundToInt(taken * 100f) : 0)} height={(taken > 0.01f ? Mathf.RoundToInt(read[1] / 255f / taken * 512f) : 0)}";
        }
    }
}
