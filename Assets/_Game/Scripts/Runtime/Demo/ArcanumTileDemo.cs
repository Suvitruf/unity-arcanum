using System.IO;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Runtime.Art;
using UnityEngine;

namespace Arcanum.Runtime.Demo
{
    /// <summary>
    /// Milestone-1 demo: pulls a real terrain tile out of an original Arcanum
    /// archive and lays it out as an isometric floor patch, proving the whole
    /// <c>.dat → .art → palette → Texture2D → Sprite</c> pipeline end to end.
    ///
    /// Defaults target <c>arcanum2.dat</c> (which holds the world tiles) and a
    /// known 78×40 ground tile. The archive is located automatically via
    /// <see cref="GameDataLocator"/>; set <see cref="ArchiveOverride"/> to point
    /// somewhere explicit.
    /// </summary>
    public sealed class ArcanumTileDemo : MonoBehaviour
    {
        [Header("Source")]
        [Tooltip("Explicit archive path. Leave empty to auto-locate by file name.")]
        public string ArchiveOverride = "";

        [Tooltip("Archive to search for when no override is set. Tiles live in arcanum2.dat.")]
        public string ArchiveFileName = "arcanum2.dat";

        [Tooltip("Virtual path of the tile inside the archive.")]
        public string TilePath = "art/tile/bg1bg21a.art";

        [Header("Layout")]
        [Min(1)] public int GridColumns = 8;
        [Min(1)] public int GridRows = 8;

        [Header("View")]
        public Color BackgroundColor = new Color(0.05f, 0.05f, 0.07f, 1f);

        private const float PixelsPerUnit = 100f;

        private void Start()
        {
            string path = ResolveArchivePath();
            if (path == null)
            {
                Debug.LogError($"{nameof(ArcanumTileDemo)}: could not find '{ArchiveFileName}'. " +
                               $"Set ArchiveOverride, or copy the .dat into <project>/GameData/.", this);
                return;
            }

            Sprite tile = LoadTileSprite(path);
            if (tile == null) return;

            BuildIsometricFloor(tile);
            FrameCamera(tile);
        }

        private string ResolveArchivePath()
        {
            if (!string.IsNullOrEmpty(ArchiveOverride) && File.Exists(ArchiveOverride))
                return ArchiveOverride;
            return GameDataLocator.Find(ArchiveFileName);
        }

        private Sprite LoadTileSprite(string archivePath)
        {
            using var archive = DatArchive.Open(archivePath);
            if (!archive.TryGetEntry(TilePath, out var entry))
            {
                Debug.LogError($"{nameof(ArcanumTileDemo)}: '{TilePath}' not found in {Path.GetFileName(archivePath)}.", this);
                return null;
            }

            ArtFile art = ArtReader.Read(archive.ReadAllBytes(entry));
            if (art.PrimaryPalette == null)
            {
                Debug.LogError($"{nameof(ArcanumTileDemo)}: '{TilePath}' has no palette.", this);
                return null;
            }

            ArtFrame frame = art.Rotations[0].Frames[0];
            Debug.Log($"{nameof(ArcanumTileDemo)}: loaded {TilePath} ({frame.Width}x{frame.Height}) " +
                      $"from {Path.GetFileName(archivePath)}.", this);

            // Centre pivot keeps the isometric maths simple.
            return ArtTextureFactory.CreateSprite(frame, art.PrimaryPalette, PixelsPerUnit, new Vector2(0.5f, 0.5f));
        }

        private void BuildIsometricFloor(Sprite tile)
        {
            // World-space half-extents of the diamond tile.
            float halfW = tile.rect.width / (2f * PixelsPerUnit);
            float halfH = tile.rect.height / (2f * PixelsPerUnit);

            // Unlit sprite material so tiles are visible regardless of 2D lighting setup.
            Shader unlit = Shader.Find("Sprites/Default");
            Material material = unlit != null ? new Material(unlit) : null;

            for (int row = 0; row < GridRows; row++)
            {
                for (int col = 0; col < GridColumns; col++)
                {
                    var go = new GameObject($"Tile_{col}_{row}");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(
                        (col - row) * halfW,
                        -(col + row) * halfH,
                        0f);

                    var sr = go.AddComponent<SpriteRenderer>();
                    sr.sprite = tile;
                    if (material != null) sr.sharedMaterial = material;
                    sr.sortingOrder = col + row; // closer tiles (lower on screen) draw on top
                }
            }
        }

        private void FrameCamera(Sprite tile)
        {
            Camera cam = Camera.main;
            if (cam == null) return;

            float halfW = tile.rect.width / (2f * PixelsPerUnit);
            float halfH = tile.rect.height / (2f * PixelsPerUnit);

            // Centre of the diamond formed by the grid corners.
            float centerX = ((GridColumns - 1) - (GridRows - 1)) * 0.5f * halfW;
            float centerY = -((GridColumns - 1) + (GridRows - 1)) * 0.5f * halfH;

            cam.orthographic = true;
            cam.transform.position = new Vector3(centerX, centerY, -10f);
            cam.orthographicSize = (GridColumns + GridRows) * halfH + 1f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = BackgroundColor;
        }
    }
}
