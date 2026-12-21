using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Magick;
using Arcanum.Runtime.Art;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.Demo
{
    /// <summary>
    /// Standalone test scene — lays out every magick spell as a station and plays its eye-candy art on a loop, so
    /// you can eyeball each spell's casting / projectile / impact art and spot wrong or missing ones. Each station
    /// is arranged by the spell's target type: <b>Self</b> plays on the caster, <b>Other</b> casts across a gap to
    /// a target NPC, <b>Location</b> casts on the floor below the caster. They all run continuously. Drop this on a
    /// single GameObject in an otherwise empty scene and press Play; it mounts the data via
    /// <see cref="GameDataLocator"/> and frames the camera itself. Reads your own legitimate Arcanum install; bundles nothing.
    /// </summary>
    public sealed class SpellGallery : MonoBehaviour
    {
        /// <summary>One animation clip (frames of rotation 0 + its frame rate) resolved from a spell eye-candy art.</summary>
        public struct Clip { public Sprite[] Frames; public float Fps; }

        [Header("Data")]
        [Tooltip("Archives to mount — needs the rules + eye-candy art + a critter for the NPC markers.")]
        [SerializeField]
        private string[] Archives = { "arcanum1.dat", "arcanum2.dat", "arcanum3.dat", "arcanum4.dat" };

        [Header("Layout")]
        [Range(1, 20)][SerializeField] private int Columns = 8;
        [SerializeField] private float CellWidth = 3f;
        [SerializeField] private float CellHeight = 3f;
        [SerializeField] private float PixelsPerUnit = 100f;
        [Tooltip("Caster→target gap for Other (single-target) spells, in world units.")]
        [SerializeField] private float TargetGap = 1.3f;
        [Tooltip("Gap between the sprite (or floor cast point) and its label, in world units.")]
        [SerializeField] private float LabelGap = 0.2f;
        [Tooltip("Pause between cast cycles (seconds) — the spell plays through, then waits this long before re-casting.")]
        [SerializeField] private float DelayBetweenCasts = 0.6f;
        [SerializeField] private Color Background = new Color(0.06f, 0.06f, 0.08f, 1f);

        private DatVirtualFileSystem _vfs;
        private Camera _cam;
        private Sprite _markerSprite; // a critter STAND sprite, reused for every caster/target NPC
        private Material _additive;   // additive blend for eye-candy glows (Arcanum/SpriteAdditive), null if absent
        private readonly List<(Vector3 pos, string text)> _labels = new List<(Vector3, string)>();

        private void Start()
        {
            _vfs = new DatVirtualFileSystem();
            int mounted = _vfs.MountGameArchives(Archives, GameDataLocator.Find);
            if (mounted == 0)
            {
                Debug.LogError("SpellGallery: no archives found. Point the data locator at your Arcanum install.");
                return;
            }

            Shader addShader = Shader.Find("Arcanum/SpriteAdditive");
            _additive = addShader != null ? new Material(addShader) : null; // glows render additively, like in-game

            MesFile spellNames = ReadMes("mes/spell.mes");
            MesFile spellList = ReadMes("rules/spelllist.mes");
            MesFile magictech = ReadMes("rules/magictech.mes");
            if (spellNames == null || spellList == null)
            {
                Debug.LogError("SpellGallery: spell rules data missing (mes/spell.mes, rules/spelllist.mes).");
                return;
            }
            List<Spell> catalog = new SpellRulesResolver(spellNames, spellList, magictech).BuildAll();

            MesFile spellEc = ReadMes("rules/spelleyecandy.mes");
            MesFile ecNames = ReadMes("art/eye_candy/eye_candy.mes");
            SpellEyeCandyResolver eye = spellEc != null && ecNames != null
                ? new SpellEyeCandyResolver(spellNames, spellEc, ecNames) : null;
            if (eye == null) Debug.LogWarning("SpellGallery: eye-candy data missing — stations will show NPC markers only.");

            _markerSprite = LoadMarker();

            int cols = Mathf.Max(1, Columns);
            int rows = Mathf.CeilToInt(catalog.Count / (float)cols);
            for (int i = 0; i < catalog.Count; i++)
                BuildStation(catalog[i], eye, CellPos(i % cols, i / cols, cols, rows));

            Debug.Log($"SpellGallery: laid out {catalog.Count} spells.");
            ConfigureCamera(cols, rows);
            ShowLabels();
        }

        private void BuildStation(Spell s, SpellEyeCandyResolver eye, Vector3 cell)
        {
            // Arrange caster + target by the spell's target type.
            Vector3 casterPos, targetPos;
            switch (s.Target)
            {
                case SpellTarget.Other: casterPos = cell + Vector3.left * (TargetGap * 0.5f); targetPos = cell + Vector3.right * (TargetGap * 0.5f); break;
                case SpellTarget.Location: casterPos = cell + Vector3.up * 0.5f; targetPos = cell + Vector3.down * 0.4f; break; // cast on the floor
                default: casterPos = targetPos = cell; break; // Self: on the caster
            }

            SpriteRenderer casterSr = PlaceMarker(casterPos);
            if (s.Target == SpellTarget.Other) PlaceMarker(targetPos); // a distinct target NPC to cast at

            Clip casting = LoadClip(eye, s, SpellFxType.Casting);
            Clip proj = LoadClip(eye, s, SpellFxType.Projectile);
            Clip impact = LoadClip(eye, s, SpellFxType.Destination);

            var go = new GameObject($"Spell_{s.Id}_{s.Name}");
            go.transform.SetParent(transform, false);
            go.AddComponent<SpellFxStation>().Init(casterPos, targetPos, s.Target != SpellTarget.Self,
                casting, proj, impact, DelayBetweenCasts, _additive);

            // Anchor the label just under the NPC's feet (or the floor cast point), not a big fixed cell offset.
            float labelY = s.Target == SpellTarget.Location ? targetPos.y - LabelGap
                : casterSr != null && casterSr.sprite != null ? casterSr.bounds.min.y - LabelGap
                : cell.y - 0.6f;
            _labels.Add((new Vector3(cell.x, labelY, 0f), $"{s.Name}\n[{s.Target}]"));
        }

        private Clip LoadClip(SpellEyeCandyResolver eye, Spell s, int fxType)
        {
            SpellFx fx = eye?.Resolve(s.Id, fxType);
            string path = fx?.ArtPath;
            if (string.IsNullOrEmpty(path) || !_vfs.Exists(path)) return default;
            try
            {
                ArtFile art = ArtReader.Read(_vfs.ReadAllBytes(path));
                if (art.Rotations.Count == 0) return default;
                ArtFrame[] fr = art.Rotations[0].Frames;
                ArtPalette pal = art.PaletteAt(fx.Palette);
                var sprites = new Sprite[fr.Length];
                for (int i = 0; i < fr.Length; i++) sprites[i] = ArtTextureFactory.CreateSprite(fr[i], pal, PixelsPerUnit);
                return new Clip { Frames = sprites, Fps = art.Fps > 0 ? art.Fps : 12f };
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"SpellGallery: '{s.Name}' fx {fxType} art '{path}' failed: {ex.Message}");
                return default;
            }
        }

        // A human STAND sprite, reused as the caster/target NPC marker (so spells read against a body).
        private Sprite LoadMarker()
        {
            try
            {
                uint artId = ((uint)ArtId.TypeCritter << 28) | (1u << 27) | ((uint)RaceArt.BodyType(Race.Human) << 24);
                string p = CritterArtResolver.Create().Resolve(artId);
                if (string.IsNullOrEmpty(p) || !_vfs.Exists(p)) return null;
                ArtFile art = ArtReader.Read(_vfs.ReadAllBytes(p));
                if (art.Rotations.Count == 0 || art.Rotations[0].Frames.Length == 0) return null;
                return ArtTextureFactory.CreateSprite(art.Rotations[0].Frames[0], art.PrimaryPalette, PixelsPerUnit);
            }
            catch { return null; }
        }

        private SpriteRenderer PlaceMarker(Vector3 pos)
        {
            if (_markerSprite == null) return null;
            var go = new GameObject("NPC");
            go.transform.SetParent(transform, false);
            go.transform.position = pos;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = _markerSprite; // sortingOrder 0 — spell fx draw above
            return sr;
        }

        private Vector3 CellPos(int col, int row, int cols, int rows)
        {
            float x = (col - (cols - 1) * 0.5f) * CellWidth;
            float y = ((rows - 1) * 0.5f - row) * CellHeight;
            return new Vector3(x, y, 0f);
        }

        private MesFile ReadMes(string path) => _vfs.Exists(path) ? MesReader.Read(_vfs.ReadAllBytes(path)) : null;

        private void ConfigureCamera(int cols, int rows)
        {
            _cam = Camera.main;
            if (_cam == null)
            {
                var camGo = new GameObject("GalleryCamera") { tag = "MainCamera" };
                _cam = camGo.AddComponent<Camera>();
            }
            _cam.orthographic = true;
            _cam.transform.position = new Vector3(0f, 0f, -10f);
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = Background;

            float halfW = cols * CellWidth * 0.5f + 0.5f;
            float halfH = rows * CellHeight * 0.5f + 0.5f;
            float aspect = _cam.aspect <= 0f ? 16f / 9f : _cam.aspect;
            _cam.orthographicSize = Mathf.Max(halfH, halfW / aspect);
        }

        // Each station's spell name and target type, hanging under the station.
        private void ShowLabels()
        {
            WorldLabels labels = WorldLabels.Create(_cam);
            foreach ((Vector3 pos, string text) in _labels) labels.Add(pos, text, 10f, WorldLabels.Anchor.Below);
        }
    }

    /// <summary>One spell's cast cycle for the <see cref="SpellGallery"/>, played on a loop with a pause between
    /// repeats: <b>cast</b> (casting art on the caster) → <b>travel</b> (projectile art flies caster→target, non-self
    /// spells) → <b>impact</b> (destination art on the target) → <b>delay</b>. Each phase lasts its clip's natural
    /// length; missing clips collapse to a brief beat so the sequence still flows.</summary>
    public sealed class SpellFxStation : MonoBehaviour
    {
        private const float TravelDur = 0.5f; // projectile flight time
        private const float MinPhase = 0.15f; // floor for an absent clip so the cycle keeps moving

        private SpellGallery.Clip _casting, _proj, _impact;
        private bool _hasProj;
        private Vector3 _from, _to;
        private float _delay;
        private SpriteRenderer _castSr, _impSr, _projSr;

        private int _phase;   // 0 cast → 1 travel → 2 impact → 3 delay
        private float _phaseT;
        private int _castF, _impF, _projF;
        private float _castAnimT, _impAnimT, _projAnimT;

        public void Init(Vector3 from, Vector3 to, bool hasProjectile,
            SpellGallery.Clip casting, SpellGallery.Clip proj, SpellGallery.Clip impact, float delay, Material additive)
        {
            _from = from; _to = to;
            _casting = casting; _proj = proj; _impact = impact;
            _hasProj = hasProjectile && proj.Frames != null && proj.Frames.Length > 0;
            _delay = Mathf.Max(0.05f, delay);
            _castSr = MakeRenderer("cast", from, 3, additive);
            _impSr = MakeRenderer("impact", to, 4, additive);
            if (_hasProj) _projSr = MakeRenderer("proj", from, 5, additive);
            HideAll();
        }

        private SpriteRenderer MakeRenderer(string name, Vector3 pos, int order, Material additive)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.position = pos;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = order;
            if (additive != null) sr.sharedMaterial = additive;
            return sr;
        }

        private void Update()
        {
            _phaseT += Time.deltaTime;
            switch (_phase)
            {
                case 0: // casting on the caster
                    Show(_casting, _castSr, ref _castAnimT, ref _castF);
                    Hide(_impSr); Hide(_projSr);
                    if (_phaseT >= PhaseLen(_casting)) Next(_hasProj ? 1 : 2);
                    break;
                case 1: // projectile flies caster→target
                    Hide(_castSr); Hide(_impSr);
                    if (_projSr != null)
                    {
                        _projSr.enabled = true;
                        _projSr.transform.position = Vector3.Lerp(_from, _to, Mathf.Clamp01(_phaseT / TravelDur));
                        Advance(_proj, ref _projAnimT, ref _projF);
                        _projSr.sprite = _proj.Frames[_projF % _proj.Frames.Length];
                    }
                    if (_phaseT >= TravelDur) Next(2);
                    break;
                case 2: // impact on the target
                    Hide(_castSr); Hide(_projSr);
                    Show(_impact, _impSr, ref _impAnimT, ref _impF);
                    if (_phaseT >= PhaseLen(_impact)) Next(3);
                    break;
                default: // delay — everything hidden, then start over
                    HideAll();
                    if (_phaseT >= _delay) { _castF = _impF = _projF = 0; Next(0); }
                    break;
            }
        }

        private void Next(int phase) { _phase = phase; _phaseT = 0f; }

        private static float PhaseLen(SpellGallery.Clip c)
            => c.Frames == null || c.Frames.Length == 0 ? MinPhase
               : Mathf.Max(MinPhase, c.Fps > 0f ? c.Frames.Length / c.Fps : 0.5f);

        private static void Show(SpellGallery.Clip clip, SpriteRenderer sr, ref float timer, ref int frame)
        {
            if (sr == null) return;
            if (clip.Frames == null || clip.Frames.Length == 0) { sr.enabled = false; return; }
            sr.enabled = true;
            Advance(clip, ref timer, ref frame);
            sr.sprite = clip.Frames[frame % clip.Frames.Length];
        }

        private static void Advance(SpellGallery.Clip clip, ref float timer, ref int frame)
        {
            if (clip.Fps <= 0f || clip.Frames.Length <= 1) return;
            timer += Time.deltaTime;
            float dur = 1f / clip.Fps;
            while (timer >= dur) { timer -= dur; frame++; }
        }

        private static void Hide(SpriteRenderer sr) { if (sr != null) sr.enabled = false; }
        private void HideAll() { Hide(_castSr); Hide(_impSr); Hide(_projSr); }
    }
}
