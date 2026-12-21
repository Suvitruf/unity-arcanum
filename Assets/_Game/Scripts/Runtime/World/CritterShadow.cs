using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Two-part shadow for a character sprite: a faint <b>blob</b> ellipse under the feet (always, grounds
    /// the critter — like the original's <c>OBJ_F_SHADOW</c>), plus a sun-driven <b>sprite projection</b>
    /// (a flattened, sheared, darkened copy of the current sprite that leans away from the sun and
    /// lengthens at dawn/dusk). Both are skipped while the critter is off-screen.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class CritterShadow : MonoBehaviour
    {
        private const float MaxLeanDegrees = 42f;
        private const float BlobAlpha = 0.32f;
        private const float MaxLightShadowAlpha = 0.5f; // darkest a lamp-cast shadow gets (right next to it)

        private SpriteRenderer _main;
        private WorldObject _body;
        private TimeOfDay _time;
        private LightCuller _lights;
        private SpriteRenderer _blob;
        private SpriteRenderer _proj;

        private float _lightQueryTimer;
        private bool _hasLight;
        private Vector2 _lightPos;
        private float _lightRadius;

        public void Init(TimeOfDay time, LightCuller lights = null, float blobWorldWidth = 0.6f)
        {
            _main = GetComponent<SpriteRenderer>();
            _body = GetComponent<WorldObject>();
            _time = time;
            _lights = lights;

            _blob = MakeChild("Shadow_Blob");
            _blob.sprite = BlobSprite();
            _blob.color = new Color(0f, 0f, 0f, BlobAlpha);
            // Scale the unit blob sprite (0.64 wide @100ppu) to roughly the requested ground footprint.
            float k = blobWorldWidth / 0.64f;
            _blob.transform.localScale = new Vector3(k, k, 1f);

            _proj = MakeChild("Shadow_Proj");
        }

        private SpriteRenderer MakeChild(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.zero; // critter sprite pivots at the feet — share it
            return go.AddComponent<SpriteRenderer>();
        }

        private void LateUpdate()
        {
            if (_main == null) return;
            // A concealed critter casts no shadow (light.c:833).
            bool visible = _main.isVisible && !ArcanumSectorDemo.IsConcealed(_body);
            int baseOrder = _main.sortingOrder;

            if (_blob != null) { _blob.enabled = visible; _blob.sortingOrder = baseOrder - 2; }

            if (!visible || _proj == null) { if (_proj != null) _proj.enabled = false; return; }

            Sprite s = _main.sprite;
            if (s == null) { _proj.enabled = false; return; }

            // --- Source 1: the sun (daytime). Shadow leans with the sun's azimuth. ---
            float sunAlpha = _time != null ? _time.ShadowAlpha : 0f;
            float sunRot = (_time != null ? _time.ShadowLean : 0f) * MaxLeanDegrees;
            float sunLen = _time != null ? _time.ShadowLength : 0.5f;

            // --- Source 2: the nearest lamp (mainly at night). Shadow points away from it, darker the
            // closer the critter stands. Query throttled — lights & critters move slowly. ---
            _lightQueryTimer -= Time.deltaTime;
            if (_lightQueryTimer <= 0f)
            {
                _lightQueryTimer = 0.2f;
                _hasLight = _lights != null && _lights.TryNearestLight(_main.transform.position, out _lightPos, out _lightRadius);
            }
            float lightAlpha = 0f, lightRot = 0f, lightLen = 0.7f;
            if (_hasLight && _lightRadius > 0.01f)
            {
                Vector2 d = (Vector2)_main.transform.position - _lightPos; // away-from-lamp direction
                float dist = d.magnitude;
                if (dist < _lightRadius)
                {
                    lightAlpha = (1f - dist / _lightRadius) * MaxLightShadowAlpha;
                    if (dist > 0.001f) lightRot = Mathf.Atan2(d.x / dist, -(d.y / dist)) * Mathf.Rad2Deg;
                    lightLen = Mathf.Lerp(0.4f, 1f, dist / _lightRadius); // longer the farther from the lamp
                }
            }

            // Use whichever source casts the stronger shadow (sun by day, lamp by night).
            float alpha, rot, len;
            if (lightAlpha >= sunAlpha) { alpha = lightAlpha; rot = lightRot; len = lightLen; }
            else { alpha = sunAlpha; rot = sunRot; len = sunLen; }

            if (alpha <= 0.002f) { _proj.enabled = false; return; }

            _proj.enabled = true;
            _proj.sprite = s;
            _proj.flipX = _main.flipX;
            _proj.color = new Color(0f, 0f, 0f, alpha);
            _proj.sortingOrder = baseOrder - 1;
            // Flip down + flatten about the feet pivot, then rotate so the shadow extends away from the light.
            _proj.transform.localScale = new Vector3(1f, -len, 1f);
            _proj.transform.localRotation = Quaternion.Euler(0f, 0f, rot);
        }

        // Shared soft-ellipse blob texture, built once.
        private static Sprite _blobSprite;
        private static Sprite BlobSprite()
        {
            if (_blobSprite != null) return _blobSprite;
            const int w = 64, h = 32;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float nx = (x - w / 2f) / (w / 2f);
                    float ny = (y - h / 2f) / (h / 2f);
                    float d = nx * nx + ny * ny;     // elliptical distance²
                    float falloff = Mathf.Clamp01(1f - d);
                    px[y * w + x] = new Color32(0, 0, 0, (byte)(falloff * falloff * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            _blobSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
            return _blobSprite;
        }
    }
}
