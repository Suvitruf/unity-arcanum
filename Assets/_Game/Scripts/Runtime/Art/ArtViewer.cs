using System.IO;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using UnityEngine;

namespace Arcanum.Runtime.Art
{
    /// <summary>
    /// Milestone-1 demo: loads one <c>.art</c> asset straight out of a <c>.dat</c>
    /// archive and draws it with a <see cref="SpriteRenderer"/>, optionally cycling
    /// through the animation frames. Drop this on a GameObject, point it at an
    /// archive and an internal art path, and press Play.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class ArtViewer : MonoBehaviour
    {
        [Tooltip("Absolute path to an Arcanum .dat archive, e.g. <project>/GameData/arcanum4.dat")]
        public string ArchivePath = "";

        [Tooltip("Virtual path of the .art inside the archive, e.g. art/tile/wtk0000.art")]
        public string ArtPath = "";

        [Tooltip("Which facing to display (0..7). Single-Rotation assets ignore this.")]
        public int Rotation = 0;

        [Tooltip("Play through the frames at the asset's own frame rate.")]
        public bool Animate = true;

        private SpriteRenderer _renderer;
        private Sprite[] _frames;
        private float _fps;
        private float _timer;
        private int _current;

        private void Awake() => _renderer = GetComponent<SpriteRenderer>();

        private void OnEnable() => Reload();

        /// <summary>Re-reads the archive and rebuilds the sprites for the current settings.</summary>
        public void Reload()
        {
            _frames = null;
            if (string.IsNullOrEmpty(ArchivePath) || string.IsNullOrEmpty(ArtPath))
            {
                Debug.LogWarning($"{nameof(ArtViewer)}: set both ArchivePath and ArtPath.", this);
                return;
            }

            if (!File.Exists(ArchivePath))
            {
                Debug.LogError($"{nameof(ArtViewer)}: archive not found at '{ArchivePath}'.", this);
                return;
            }

            using var archive = DatArchive.Open(ArchivePath);
            if (!archive.TryGetEntry(ArtPath, out var entry))
            {
                Debug.LogError($"{nameof(ArtViewer)}: '{ArtPath}' not found in {Path.GetFileName(ArchivePath)}.", this);
                return;
            }

            ArtFile art = ArtReader.Read(archive.ReadAllBytes(entry));
            ArtPalette palette = art.PrimaryPalette;
            if (palette == null)
            {
                Debug.LogError($"{nameof(ArtViewer)}: '{ArtPath}' carries no palette.", this);
                return;
            }

            int rot = Mathf.Clamp(Rotation, 0, art.RotationCount - 1);
            ArtFrame[] sourceFrames = art.Rotations[rot].Frames;
            _frames = new Sprite[sourceFrames.Length];
            for (int i = 0; i < sourceFrames.Length; i++)
                _frames[i] = ArtTextureFactory.CreateSprite(sourceFrames[i], palette);

            _fps = art.Fps > 0 ? art.Fps : 10f;
            _current = 0;
            _timer = 0f;
            if (_frames.Length > 0) _renderer.sprite = _frames[0];

            Debug.Log($"{nameof(ArtViewer)}: loaded {ArtPath} — {art.RotationCount} Rotation(s), " +
                      $"{sourceFrames.Length} frame(s), {art.PaletteCount} palette(s), {art.Fps} fps.", this);
        }

        private void Update()
        {
            if (!Animate || _frames == null || _frames.Length <= 1) return;

            _timer += Time.deltaTime;
            float frameDuration = 1f / _fps;
            while (_timer >= frameDuration)
            {
                _timer -= frameDuration;
                _current = (_current + 1) % _frames.Length;
                _renderer.sprite = _frames[_current];
            }
        }
    }
}
