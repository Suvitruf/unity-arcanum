using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The shadow of a creature, as in the original (light.c:shadow_apply, object.c:716): one drawn picture
    /// under the feet (<c>OBJ_F_SHADOW</c>), the same at any hour and by any lamp, taken away from the ground.
    /// <para>With the option <c>GameplaySettings.ProjectedShadows</c> there is one more, which the original
    /// does not have: the figure itself laid on the ground, away from the sun under the open sky by day, and from
    /// the nearest lamp where that is stronger.</para>
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class CritterShadow : MonoBehaviour
    {
        private const float Darkest = 0.5f; // of a shadow by a lamp, right next to it; the sun counts as much

        // The picture in its own colours. The engine keeps one of its palettes of shadows beside it (light.c,
        // dword_602E58), but draws without it: the flags are 0x2020 (0x43BA28), no palette override.
        private static readonly Color32 Shade = new Color32(255, 255, 255, 255);
        private static readonly Color32 ShadeInWater = new Color32(92, 92, 92, 255); // 0x43BB0A

        private WorldLight _light;
        private SunShadows _sun;
        private WorldMaterials _materials;
        private SpriteRenderer _main;
        private WorldObject _body;
        private SpriteRenderer _shadow;
        private SpriteRenderer _projection;
        private uint _shadowArtId;

        private float _sourceTimer;
        private bool _isInSun;
        private bool _hasLamp;
        private Vector2 _lamp;
        private float _lampRadius;
        private Material _material;
        private Vector2 _across, _up; // how the figure lies now
        private Vector3 _shift;       // both lie as low as the creature is drawn

        internal bool IsCast => _shadow && _shadow.enabled;

        internal bool IsProjected => _projection && _projection.enabled;

        internal bool IsBySun { get; private set; }

        public void Init(WorldLight light, SunShadows sun, WorldMaterials materials)
        {
            _light = light;
            _sun = sun;
            _materials = materials;
            _main = GetComponent<SpriteRenderer>();
            _shadow = MakeChild("Shadow", transform, materials.Shadow);
        }

        // The object is often put on after the shadow.
        private void Start() => _body = GetComponent<WorldObject>();

        private static SpriteRenderer MakeChild(string name, Transform parent, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false); // the art hangs on the feet, as the creature's does
            var view = go.AddComponent<SpriteRenderer>();
            view.sharedMaterial = material;
            view.enabled = false;
            return view;
        }

        private void LateUpdate()
        {
            if (!_shadow || !_body) return;
            // A concealed critter casts no shadow (light.c:833), nor does a body on the ground (object.c:709).
            bool isCast = _main.isVisible && !_body.IsFlat && !Concealment.IsOn(_body);
            if (isCast)
            {
                if (_shadowArtId != _body.ShadowArtId)
                {
                    _shadowArtId = _body.ShadowArtId;
                    _shadow.sprite = _light.ShadowSprite(_shadowArtId);
                }
                _shadow.color = _body.IsWading ? ShadeInWater : Shade;
                _shadow.sortingOrder = _main.sortingOrder + DrawOrder.ShadowLayer;
                Vector3 shift = _body.PictureShift / _body.DrawnScale; // the shadow is as large as the creature, the water as deep
                if (shift != _shift)
                {
                    _shift = shift;
                    _shadow.transform.localPosition = shift;
                    if (_projection) _projection.transform.parent.localPosition = shift;
                }
            }

            _shadow.enabled = isCast;
            bool isProjected = isCast && _sun.IsWanted && Project();
            if (_projection) _projection.enabled = isProjected;
        }

        // By the stronger source, the sun or the nearest lamp. False if neither is strong enough.
        private bool Project()
        {
            // The lamps stay and the creatures move slowly: five times a second is enough.
            _sourceTimer -= Time.deltaTime;
            if (_sourceTimer <= 0f)
            {
                _sourceTimer = 0.2f;
                _isInSun = _sun.IsInSun(transform.position);
                _hasLamp = _light.TryNearestLamp(transform.position, out _lamp, out _lampRadius);
            }

            float sun = _isInSun ? _sun.Strength * Darkest : 0f;
            Vector2 away = (Vector2)transform.position - _lamp;
            float distance = away.magnitude;
            float lamp = _hasLamp ? (1f - distance / _lampRadius) * Darkest : 0f;
            bool isBySun = sun > lamp;
            if (Mathf.Max(sun, lamp) <= 0.002f) return false;

            if (isBySun)
            {
                // As the shadows of the houses fall: every point goes aside by its height, the feet stay.
                Vector2 shift = _sun.Shift;
                Show(_materials.SunShadow, Color.white, Vector2.right, new Vector2(shift.x, -shift.y));
            }
            else
            {
                // Turned away from the lamp, longer the farther from it.
                Vector2 down = distance > 0.001f ? away / distance : Vector2.down;
                Show(_materials.OwnColors, new Color(0f, 0f, 0f, lamp), new Vector2(-down.y, down.x), down * Mathf.Lerp(0.4f, 1f, distance / _lampRadius));
            }

            IsBySun = isBySun;
            return true;
        }

        // The figure on the ground: where its width goes and where its height goes.
        private void Show(Material material, Color color, Vector2 across, Vector2 up)
        {
            if (!_projection) _projection = MakeChild("Figure", MakeSlant(), material);
            if (!ReferenceEquals(material, _material)) _projection.sharedMaterial = _material = material;
            if (across != _across || up != _up)
            {
                _across = across;
                _up = up;
                Slant(across, up, out float turnOfFigure, out Vector2 stretch, out float turnOfAll);
                Transform slant = _projection.transform.parent;
                _projection.transform.localRotation = Quaternion.Euler(0f, 0f, turnOfFigure);
                slant.localScale = new Vector3(stretch.x, stretch.y, 1f);
                slant.localRotation = Quaternion.Euler(0f, 0f, turnOfAll);
            }

            _projection.sprite = _main.sprite;
            _projection.flipX = _main.flipX;
            _projection.color = color;
            _projection.sortingOrder = _shadow.sortingOrder - 1; // on the ground, under everything that stands
        }

        private Transform MakeSlant()
        {
            Transform slant = new GameObject("ProjectedShadow").transform;
            slant.SetParent(transform, false);
            slant.localPosition = _shift;
            return slant;
        }

        /// <summary>One transform cannot slant a picture, two can: the inner one turns it, the outer one stretches it
        /// and turns it again (the singular values of the matrix with the columns <paramref name="across"/> and
        /// <paramref name="up"/>). The turns are in degrees.</summary>
        internal static void Slant(Vector2 across, Vector2 up, out float inner, out Vector2 stretch, out float outer)
        {
            float e = (across.x + up.y) * 0.5f, f = (across.x - up.y) * 0.5f, g = (across.y + up.x) * 0.5f, h = (across.y - up.x) * 0.5f;
            float q = Mathf.Sqrt(e * e + h * h), r = Mathf.Sqrt(f * f + g * g);
            float first = Mathf.Atan2(g, f) * Mathf.Rad2Deg, second = Mathf.Atan2(h, e) * Mathf.Rad2Deg;
            inner = (second - first) * 0.5f;
            outer = (second + first) * 0.5f;
            stretch = new Vector2(q + r, q - r);
        }
    }
}
