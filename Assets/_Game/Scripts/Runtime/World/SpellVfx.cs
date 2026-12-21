using System;
using Arcanum.Magick;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// A single, reusable spell visual. Given real art frames it plays an animated <c>.art</c> (a missile that
    /// flies caster→target, or an impact/cast clip that plays once); with no frames it falls back to an animated
    /// procedural effect (a college-tinted glowing orb / expanding burst). Designed to be POOLED: it never
    /// destroys itself — on completion it invokes a done-callback (which the pool lease disposes, returning it
    /// here). Created via <see cref="Create"/>, rented through the DI object pool (<c>SpellVfxPlayer</c>).
    /// </summary>
    public sealed class SpellVfx : MonoBehaviour
    {
        private const float DefaultProjectileSpeed = 14f; // world units/sec ≈ the engine's "Proj Speed: 4"
        private const float FlashDuration = 0.35f;

        /// <summary>World units/sec for a SpellEyeCandy.mes <c>Proj Speed:</c> value (path steps per anim ping;
        /// engine default 4 ↔ our long-standing 14 u/s, scaled proportionally).</summary>
        public static float ProjectileWorldSpeed(int projSpeed) =>
            projSpeed > 0 ? projSpeed * (DefaultProjectileSpeed / 4f) : DefaultProjectileSpeed;

        private const float StepSeconds = 0.035f;
        private int _spellSamples, _spellStride;

        // path_make_straight includes both endpoints. Each pair of signed offsets takes
        // two bytes in the original 200-byte path. A shot on the same tile needs no path.
        internal static int SpellFlightSamples(Vector2Int delta)
        {
            int pixels = Mathf.Max(40 * Mathf.Abs(delta.y - delta.x), 20 * Mathf.Abs(delta.x + delta.y));
            if (pixels == 0) return 0;
            return pixels >= 1000 ? -1 : pixels / 10 + 1;
        }

        internal static int SpellFlightTicks(Vector2Int delta, int speed)
        {
            int samples = SpellFlightSamples(delta);
            int steps = speed > 0 ? speed : 4;
            return samples <= 0 ? samples : (samples + steps - 1) / steps;
        }

        // First move on the next animation update, then 35 ms per group. The final
        // sample stays on the destination for one frame of the projectile art.
        internal static float SpellFlightDuration(int ticks, float fps)
            => ticks <= 0 ? 0f : (ticks - 1) * StepSeconds + (fps > 0 ? Mathf.Floor(1000f / fps) : 100f) * 0.001f;

        private int SamplesReached => _t <= 0f ? 0 :
            Mathf.Min(_spellSamples, (1 + Mathf.FloorToInt(_t / StepSeconds)) * _spellStride);

        private void PositionProjectile()
        {
            float fraction = _spellSamples > 1
                ? (SamplesReached * 10 - 1f) / ((_spellSamples - 1) * 10)
                : _t / _dur;
            transform.position = Vector3.Lerp(_from, _to, fraction);
        }

        private SpriteRenderer _sr;
        private SpriteRenderer _back, _anchorRenderer;
        private Material _normalMaterial;
        private Light2D _light;
        private Sprite[] _backFrames;
        private float _backFps;
        private float _scale = 1f;
        private int _sortOffset = 1;
        private bool _authored;
        private bool _reverse;

        private enum Mode { Idle, Projectile, Flash, Loop }

        private Mode _mode;
        private Vector3 _from, _to;
        private Color _color;
        private float _t, _dur;
        private Action _onDone;
        private Func<float, bool> _projectileProgress;
        private Action<int> _onFrame;
        private int _lastReportedFrame;
        public float Elapsed => _t;
        private Sprite[] _frames; // real animated art; null ⇒ procedural
        private float _fps;
        private Transform _follow; // a flash tracks this each frame (caster/target), so it moves with them
        private bool _hadFollow;   // loop was attached to a live transform — if it dies, the loop dies with it

        public static SpellVfx Create()
        {
            var go = new GameObject("SpellVfx");
            if (Application.isPlaying) DontDestroyOnLoad(go); // survives sector streaming / map loads
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 5000; // above world sprites, below floating text (6000)
            Material normal = sr.sharedMaterial;
            Material add = AdditiveMaterial();
            if (add != null) sr.sharedMaterial = add; // spell eye-candy is authored additive — see note below
            var vfx = go.AddComponent<SpellVfx>();
            vfx._sr = sr;
            vfx._normalMaterial = normal;
            go.SetActive(false);
            return vfx;
        }

        // Spell eye-candy art is authored for ADDITIVE compositing: bright sparks on a black field, where the black
        // is meant to drop out and the bright bits glow. With the default alpha material the black renders as a murky
        // opaque block (the "colourless" effect). Reuse the project's Arcanum/SpriteAdditive shader — the same one
        // the world's lamp halos/glows use (ArcanumSectorDemo._additiveMaterial) — so it composites correctly.
        // Shared (no per-instance state — colour rides on SpriteRenderer.color), so all pooled VFX use one material.
        private static Material _additiveMaterial;

        private static Material AdditiveMaterial()
        {
            if (_additiveMaterial == null)
            {
                Shader sh = Shader.Find("Arcanum/SpriteAdditive");
                if (sh != null) _additiveMaterial = new Material(sh) { name = "SpellVfx Additive (shared)" };
            }

            return _additiveMaterial;
        }

        public void PlayProjectile(Vector3 from, Vector3 to, Color color, Sprite[] frames, float fps, Action onArrive,
            float speed = 0f, Func<float, bool> projectileProgress = null, float duration = 0f, int spellSamples = 0, int stride = 4)
        {
            gameObject.SetActive(true); // the pool only onRent-activates NEW objects, not recycled ones
            _mode = Mode.Projectile;
            _spellSamples = spellSamples;
            _spellStride = stride > 0 ? stride : 4;
            _from = from;
            _to = to;
            _color = color;
            _onDone = onArrive;
            _projectileProgress = projectileProgress;
            _follow = null;
            _t = 0f;
            _dur = duration > 0 ? duration : Mathf.Max(0.08f, Vector3.Distance(from, to) / (speed > 0f ? speed : DefaultProjectileSpeed));
            BeginArt(frames, fps);
            transform.position = from;
        }

        /// <summary>An overlay that stays attached to <paramref name="follow"/> and loops its clip until the
        /// done-callback owner stops it (a maintained spell's <c>anim_forever</c> eye-candy — e.g. Strength of
        /// Earth's glow). Never finishes on its own; call <see cref="StopLoop"/> (which fires the callback so
        /// the pool lease returns it).</summary>
        public void PlayLoop(Transform follow, Color color, Sprite[] frames, float fps, Action onStopped)
        {
            gameObject.SetActive(true);
            _mode = Mode.Loop;
            _color = color;
            _onDone = onStopped;
            _follow = follow;
            _hadFollow = follow;
            _t = 0f;
            _dur = 0f;
            BeginArt(frames, fps);
            if (follow) transform.position = follow.position;
        }

        /// <summary>Stop a looping overlay (the maintained spell ended) — invokes the done-callback once.</summary>
        public void StopLoop()
        {
            if (_mode == Mode.Loop) Finish();
        }

        /// <summary>Ends this lease regardless of playback mode. The caller's lease guard prevents an
        /// old stop handle from stopping a later renter of this pooled component.</summary>
        public void Stop() { if (_mode != Mode.Idle) Finish(); }

        public void PlayFlash(Vector3 at, Color color, Sprite[] frames, float fps, Action onDone, Transform follow = null)
        {
            gameObject.SetActive(true);
            _mode = Mode.Flash;
            _color = color;
            _onDone = onDone;
            _follow = follow;
            _hadFollow = follow;
            _t = 0f;
            _dur = frames != null && frames.Length > 0 && fps > 0f ? frames.Length / fps : FlashDuration;
            BeginArt(frames, fps);
            transform.position = follow ? follow.position : at;
        }

        /// <summary>Apply one complete authored eye-candy slot after starting playback. Back art and
        /// light share the lease, so dismissal and target destruction release every layer together.</summary>
        public void Configure(SpellFx fx, Sprite[] backFrames, float backFps, Transform anchor, Sprite lightSprite,
            bool reverse = false, bool randomStart = false, Action<int> onFrame = null, float elapsed = 0f)
        {
            _authored = true;
            _reverse = reverse;
            _onFrame = onFrame;
            if (elapsed > 0f) _t = elapsed;
            if (_mode == Mode.Projectile) PositionProjectile();
            if (elapsed <= 0f && randomStart && _mode == Mode.Loop && _frames != null && _fps > 0f)
                _t = UnityEngine.Random.Range(0, _frames.Length) / _fps;
            _lastReportedFrame = _fps > 0 ? Mathf.FloorToInt(_t * _fps) : 0;
            _scale = fx.ScalePercent / 100f;
            transform.localScale = Vector3.one * _scale;
            _sr.enabled = _frames != null; // sound/light-only entries must not invent an orb
            _sr.sharedMaterial = fx.Translucent ? AdditiveMaterial() : _normalMaterial;
            _anchorRenderer = anchor ? anchor.GetComponent<SpriteRenderer>() : null; // once per rent
            _sortOffset = fx.Layer == SpellFxLayer.Background || fx.Layer == SpellFxLayer.Underlay ? -1 : 1;
            _backFrames = backFrames != null && backFrames.Length > 0 ? backFrames : null;
            _backFps = backFps;
            if (_backFrames != null)
            {
                if (!_back)
                {
                    var go = new GameObject("Back layer");
                    go.transform.SetParent(transform, false);
                    _back = go.AddComponent<SpriteRenderer>();
                }
                _back.enabled = true;
                _back.sprite = _backFrames[0];
                _back.color = Color.white;
                _back.sharedMaterial = _sr.sharedMaterial;
                if (_mode == Mode.Flash && backFps > 0) _dur = Mathf.Max(_dur, _backFrames.Length / backFps);
            }
            if (fx.LightArtNumber >= 0 && lightSprite)
            {
                if (!_light)
                {
                    var go = new GameObject("Authored light");
                    go.transform.SetParent(transform, false);
                    _light = go.AddComponent<Light2D>();
                    _light.lightType = Light2D.LightType.Sprite;
                    _light.intensity = 1f;
                }
                _light.lightCookieSprite = lightSprite;
                _light.color = new Color32((byte)(fx.LightColor >> 16), (byte)(fx.LightColor >> 8), (byte)fx.LightColor, 255);
                _light.enabled = true;
            }
            UpdateSorting();
            if (_frames != null) _sr.sprite = FrameAt(_frames, _fps);
            if (_backFrames != null) _back.sprite = FrameAt(_backFrames, _backFps);
        }

        private void UpdateSorting()
        {
            int order = _anchorRenderer ? _anchorRenderer.sortingOrder : 5000;
            int layer = _anchorRenderer ? _anchorRenderer.sortingLayerID : 0;
            _sr.sortingLayerID = layer;
            _sr.sortingOrder = order + _sortOffset;
            if (_back)
            {
                _back.sortingLayerID = layer;
                _back.sortingOrder = order - 1;
            }
        }

        // Set up either the real-art clip or the procedural sprite.
        private void BeginArt(Sprite[] frames, float fps)
        {
            _sr.enabled = true;
            _frames = frames != null && frames.Length > 0 ? frames : null;
            _fps = fps;
            if (_frames != null)
            {
                _sr.sprite = _frames[0];
                _sr.color = Color.white; // real art carries its own colour
                transform.localScale = Vector3.one;
            }
            else
            {
                _sr.sprite = DotSprite();
                transform.localScale = Vector3.one * (_mode == Mode.Projectile ? 0.28f : 0.2f);
                SetColor(_color, 1f);
            }
        }

        /// <summary>Pool onReturn: clear state + hide. Idempotent (safe to call mid-Update).</summary>
        public void Recycle()
        {
            _mode = Mode.Idle;
            _projectileProgress = null;
            _onDone = null;
            _onFrame = null;
            _frames = null;
            _follow = null;
            _hadFollow = false;
            _anchorRenderer = null;
            _backFrames = null;
            _authored = false;
            _reverse = false;
            _scale = 1f;
            _sortOffset = 1;
            if (_back) { _back.enabled = false; _back.sprite = null; }
            if (_light) { _light.enabled = false; _light.lightCookieSprite = null; }
            // The editor can tear down the pooled renderer before the world releases its last lease.
            if (!_sr || !this) return;
            _sr.sprite = null;
            _sr.sortingLayerID = 0;
            _sr.sortingOrder = 5000;
            _sr.sharedMaterial = AdditiveMaterial();
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }

        private void Update() => Advance(Time.deltaTime);

        /// <summary>Advances animation and authored frame callbacks. Exposed for deterministic playback tests.</summary>
        public void Advance(float seconds)
        {
            if (_mode == Mode.Idle) return;
            // A looping overlay whose host object was destroyed (sector unload / map teardown) must die
            // with it — the vfx pool is DontDestroyOnLoad, so an orphaned anim_forever loop would keep
            // rendering at stale world coords FOREVER (the "wandering ghost": the cave spirit's
            // Speak-with-Dead sustain haunting other maps after leaving the cave).
            if ((_mode == Mode.Loop || _mode == Mode.Flash) && _hadFollow && !_follow)
            {
                Finish();
                return;
            }
            _t += Mathf.Max(0f, seconds);
            if (_mode == Mode.Projectile && _projectileProgress != null && _projectileProgress(Mathf.Clamp01(_t / _dur)))
            {
                Finish();
                return;
            }
            if ((_mode == Mode.Flash || _mode == Mode.Loop) && _follow)
                transform.position = _follow.position; // track caster/target

            if (_authored)
            {
                UpdateSorting();
                if (_onFrame != null && _frames != null && _fps > 0)
                {
                    int current = Mathf.FloorToInt(_t * _fps);
                    if (_mode == Mode.Flash) current = Mathf.Min(current, _frames.Length - 1);
                    while (_lastReportedFrame < current)
                    {
                        int frame = ++_lastReportedFrame % _frames.Length;
                        _onFrame.Invoke(_reverse ? _frames.Length - 1 - frame : frame);
                        if (_mode == Mode.Idle) return;
                    }
                }
                if (_frames != null) _sr.sprite = FrameAt(_frames, _fps);
                if (_backFrames != null) _back.sprite = FrameAt(_backFrames, _backFps);
                if (_mode == Mode.Projectile) PositionProjectile();
                if (_mode != Mode.Loop && _t >= _dur) Finish();
                return;
            }

            if (_frames != null) // real animated art
            {
                int n = _frames.Length;
                int f = _fps > 0f ? Mathf.FloorToInt(_t * _fps) : 0;
                if (_mode == Mode.Loop) // anim_forever: cycle until StopLoop
                {
                    _sr.sprite = _frames[((f % n) + n) % n];
                    return;
                }
                if (_mode == Mode.Projectile)
                {
                    _sr.sprite = _frames[((f % n) + n) % n]; // loop the missile clip while flying
                    transform.position = Vector3.Lerp(_from, _to, Mathf.Clamp01(_t / _dur));
                    if (_t >= _dur) Finish();
                }
                else // Flash / impact: play the clip once
                {
                    if (f >= n)
                    {
                        Finish();
                        return;
                    }

                    _sr.sprite = _frames[f];
                }

                return;
            }

            // Procedural fallback (animated).
            if (_mode == Mode.Loop) // gentle pulsing aura until stopped
            {
                transform.localScale = Vector3.one * (0.22f * (1f + 0.15f * Mathf.Sin(_t * 6f)));
                SetColor(_color, 0.6f);
                return;
            }

            float k = _dur > 0f ? Mathf.Clamp01(_t / _dur) : 1f;
            if (_mode == Mode.Projectile)
            {
                transform.position = Vector3.Lerp(_from, _to, k);
                transform.localScale = Vector3.one * (0.28f * (1f + 0.22f * Mathf.Sin(_t * 28f))); // pulse
                if (k >= 1f) Finish();
            }
            else // expanding burst
            {
                transform.localScale = Vector3.one * Mathf.Lerp(0.15f, 1.1f, k);
                SetColor(_color, 1f - k);
                if (k >= 1f) Finish();
            }
        }

        internal int AnimationFrame => _frames != null ? FrameIndex(_frames, _fps) : 0;

        private Sprite FrameAt(Sprite[] frames, float fps) => frames[FrameIndex(frames, fps)];

        private int FrameIndex(Sprite[] frames, float fps)
        {
            int frame = _mode == Mode.Projectile && _spellSamples > 0 ? SamplesReached
                : fps > 0 ? Mathf.FloorToInt(_t * fps) : 0;
            frame = _mode == Mode.Flash ? Mathf.Min(frame, frames.Length - 1) : frame % frames.Length;
            return _reverse ? frames.Length - 1 - frame : frame;
        }

        private void Finish()
        {
            _mode = Mode.Idle; // before the callback, so a re-entrant return is a no-op
            Action done = _onDone;
            _onDone = null;
            done?.Invoke();
        }

        private void SetColor(Color c, float a)
        {
            c.a = a;
            _sr.color = c;
        }

        // A soft white radial dot, generated once and tinted per cast (procedural fallback only).
        private static Sprite _dot;

        private static Sprite DotSprite()
        {
            if (_dot != null) return _dot;
            const int n = 32;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            float r = n * 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x - r + 0.5f, dy = y - r + 0.5f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / r;
                    float a = Mathf.Clamp01(1f - d);
                    a *= a;
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }

            tex.SetPixels32(px);
            tex.Apply(false);
            _dot = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 32f);
            return _dot;
        }
    }
}
