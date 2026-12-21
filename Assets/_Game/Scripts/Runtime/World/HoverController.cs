using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Mouse-over highlight + name tooltip for World objects. Each frame it hit-tests the cursor
    /// against <see cref="WorldState.Objects"/> (no colliders), picks the top-most by sorting order,
    /// tints it, and shows its name by the cursor (a UGUI label on a canvas of its own).
    /// <para>It is also how the player LOOKS at a thing, as in the engine (ui/intgame.c
    /// <c>sub_551910</c>, on <c>TIG_MESSAGE_MOUSE_IDLE</c>): once the pointer has rested on an object
    /// for 35 ms the object's examine script runs and the message window describes it — once per
    /// rest, so the smallest move followed by a rest looks again.</para>
    /// </summary>
    public sealed class HoverController : MonoBehaviour
    {
        // tig mouse.c:218: the pointer is idle once it has not moved for more than this.
        private const float RestSeconds = 0.035f;

        public Camera Cam;
        public WorldState World;
        [Tooltip("The world the examine scripts run in, and whose combat mode narrows what can be pointed at.")]
        public ArcanumSectorDemo Demo;
        [Tooltip("Sprite colour multiplier applied to the hovered object.")]
        public Color HighlightTint = new Color(1f, 0.86f, 0.45f);

        private const int LabelOrder = 20; // canvas order: over the interface (0)
        // From the pointer, in 800×600 units: clear of the pointer's art, which reaches 26 to the right
        // of its hot spot (cursor.art 24x27, skillcur.art 26x33).
        private static readonly Vector2 LabelOffset = new Vector2(28f, 6f);

        public WorldObject SpellHighlight { get; set; }
        internal WorldObject PortraitHighlight { get; set; }
        private WorldObject _hot;
        private Color _hotOriginalColor;
        private UI.InterfaceHud _hud; // lazily found — drives the rotwin's bottom-centre info line
        private GameObject _labelCanvas;
        private RectTransform _label;
        private TMP_Text _labelText;
        private string _labelName;
        private readonly UI.GroundItemLabels _groundLabels = new UI.GroundItemLabels();
        private Vector2 _restingAt;
        private float _movedAt;
        private bool _isExamined;  // this rest has had its look
        private bool _isDescribed; // the message window may be showing a thing the pointer was on
        private int _pointerMode;  // 0 main, 1 a spell aimed, 2 a skill aimed, 3 any other mode
        private bool _leftAlt, _rightAlt;
        private PlayerController _attacker;
        private WorldObject _attackTarget;
        private int _targetDamage;
        private int _hotWounds;    // the hovered creature's damage and fatigue when it was last described

        // AG_ATTACK and AG_ATTEMPT_ATTACK register a second source of health notifications
        // (anim_private.c, sub_5570A0). It never moves the pointer highlight.
        internal void TrackAttack(PlayerController attacker, WorldObject target)
        {
            _attacker = attacker;
            _attackTarget = target;
            Describe(target);
        }

        private void Update()
        {
            if (!Cam || World == null) return;

            // Suppress world hover/tooltip when the cursor is over the HUD/UI (same guard as click-to-move) — so
            // a HUD button doesn't show a world object's tooltip behind it. Clearing _hot also hides the name label.
            Controls.GameInput input = Controls.GameInput.Instance;
            bool offWorld = !input.PointerPresent || Controls.PointerUi.IsOverUi();
            // With a window open the world is not looked at (the engine is in none of its world modes).
            bool nothing = offWorld || (Demo && Demo.HasOpenWindows);
            // In combat mode the pointer goes through followers and the dead, unless Alt is held — not
            // while a spell is being aimed, which may pick them (intgame.c sub_551F80: main mode only).
            bool leftAlt = input.KeyHeld(KeyCode.LeftAlt), rightAlt = input.KeyHeld(KeyCode.RightAlt);
            bool main = Demo && !Demo.IsTargetingSpell && !Demo.IsTargetingSkill && !Demo.IsAimingRepair
                && !Demo.IsTargetingItem && !Demo.IsTargetingThrow && !Demo.IsOrderingFollower;
            WorldObject best = null;
            if (!nothing)
            {
                Vector3 point = Cam.ScreenToWorldPoint(input.PointerPosition);
                best = main ? Demo.MainPointerTarget(point, leftAlt || rightAlt) : World.ObjectUnder(point);
                if (!main && best && Demo) best = Demo.SleeperFor(best);
            }
            if (main && best && best == _hot && (_leftAlt != leftAlt || _rightAlt != rightAlt))
                Demo.PreviewActionPointsOn(best);
            _leftAlt = leftAlt;
            _rightAlt = rightAlt;

            if (best && Demo && Demo.IsTargetingItem && !Demo.CanAimItemAt(best)) best = null;
            if (best && Demo && Demo.IsTargetingSpell && !Demo.IsTargetingGroundSpell &&
                !Demo.CanAimSpellAt(best, input.KeyHeld(KeyCode.LeftAlt) || input.KeyHeld(KeyCode.RightAlt))) best = null;

            if (SpellHighlight) best = SpellHighlight;
            else if (PortraitHighlight) best = PortraitHighlight;
            Vector2 at = input.PointerPosition;
            bool moved = at != _restingAt;
            if (moved || best != _hot)
            {
                _restingAt = at;
                _movedAt = Time.unscaledTime;
                _isExamined = false;
            }

            // Coming into the main mode or into a spell's or a skill's aim, the engine looks at once at
            // what the pointer is on, with no rest waited for (intgame_mode_set → sub_5517F0,
            // intgame.c:5033): the bar goes from the aim's four points to the click's cost and back.
            int mode = !Demo ? 0 : Demo.IsTargetingSpell ? 1 : Demo.IsTargetingSkill || Demo.IsAimingRepair ? 2
                : Demo.IsTargetingItem || Demo.IsTargetingThrow || Demo.IsOrderingFollower || Demo.HasOpenWindows ? 3 : 0;
            if (mode != _pointerMode)
            {
                if (Demo && (_pointerMode == 1 || _pointerMode == 2)) Demo.PreviewAimCost();
                _pointerMode = mode;
                if (mode != 3) Look();
            }

            // A change of the hovered creature's health or fatigue describes it afresh, and asks afresh
            // what the click costs (intgame_refresh_health_bar 0x5571C0 → sub_57CCF0).
            if (best && best == _hot && _isExamined && Wounds(best) != _hotWounds) Look();

            // sub_553A70 restores the attack description once when leaving an object for bare ground.
            bool release = moved && _attackTarget && _hot && !best && !nothing;
            if (best != _hot)
            {
                if (_hot && _hot.View) _hot.View.color = _hotOriginalColor; // restore
                _hot = best;
                if (_hot && _hot.View)
                {
                    _hotOriginalColor = _hot.View.color;
                    _hot.View.color = HighlightTint;
                }

            }

            // On empty ground the message window is wiped; on a thing it is filled when the pointer
            // rests. Off the world — on the interface — it keeps what it says (intgame.c sub_553A70
            // does nothing when the pointer is not over the world's window).
            if (!_hot && !offWorld && _isDescribed && !_attackTarget) ClearDescription();

            if (!SpellHighlight && !PortraitHighlight && !_isExamined && Time.unscaledTime - _movedAt >= RestSeconds)
            {
                if (_hot)
                {
                    _isExamined = true;
                    Describe(_hot);
                }
                else if (!nothing && Demo)
                {
                    // Bare ground: in a turn-based fight the bar shows what the walk there would cost
                    // (sub_551910 → combat_check_move_to).
                    _isExamined = true;
                    Demo.PreviewActionPointsTo(Demo.WorldToTileRender(Cam.ScreenToWorldPoint(at)));
                }
            }

            // Describe records damage for both sources so a hovered attack target only runs
            // SAP_EXAMINE once per health change. Fatigue alone only affects the hovered object.
            if (_attackTarget)
            {
                if (release || Damage(_attackTarget) != _targetDamage) Describe(_attackTarget);
                if (release || !_attacker || !_attacker.IsAttacking) _attackTarget = null;
            }
        }

        private static int Damage(WorldObject target) => target.Critter?.Stats.HpDamage ?? target.HpDamage;

        // What is under the pointer is looked at now, as if the pointer had just come to rest.
        private void Look()
        {
            _isExamined = false;
            _movedAt = Time.unscaledTime - RestSeconds;
        }

        private static int Wounds(WorldObject target)
            => target.Critter == null ? target.HpDamage : target.Critter.Stats.HpDamage * 100003 + target.Critter.Stats.FatigueDamage;

        // The rotwin block: type-specific info (name, HP, reaction, lock, …) — after the thing's examine
        // script, which may ask for none.
        private void Describe(WorldObject obj)
        {
            if (obj == _attackTarget) _targetDamage = Damage(obj);
            if (obj == _hot) _hotWounds = Wounds(obj);
            _isDescribed = true;
            if (Demo)
            {
                Demo.ExamineUnderPointer(obj);
                return;
            }
            if (_hud == null) _hud = FindFirstObjectByType<UI.InterfaceHud>();
            _hud?.SetRolloverObject(obj);
        }

        private void ClearDescription()
        {
            _isDescribed = false;
            if (Demo)
            {
                Demo.ClearExamined();
                return;
            }
            if (_hud == null) _hud = FindFirstObjectByType<UI.InterfaceHud>();
            _hud?.SetRolloverObject(null);
        }

        // ── the name at the cursor (ours — the engine names the object in the message window only) ────

        private void LateUpdate()
        {
            bool labeled = false;
            if (Demo && World != null && Cam && Demo.Gameplay.GroundItemLabels
                && Controls.GameInput.Instance.GroundItemLabelsHeld
                && Controls.InputMap.Instance.TopContext == Controls.InputContext.Gameplay && !Controls.InputMap.Instance.IsCapturing
                && !Demo.IsUiOpen && !Demo.IsChangingMap && !Demo.WorldMapTravelActive)
                labeled = _groundLabels.Show(World.GroundItems, Cam, _hot);
            else _groundLabels.Hide();

            string name = _hot && !labeled ? _hot.EffectiveName : null;
            bool shown = !string.IsNullOrEmpty(name);
            if (_label && _label.gameObject.activeSelf != shown) _label.gameObject.SetActive(shown);
            if (!shown) return;
            if (!_label) BuildLabel();

            // EffectiveName: unmet critters show their generic description ("Half Elf Priest") until a
            // conversation marks them met — then the real name ("Arbalah").
            if (name != _labelName)
            {
                _labelName = name;
                _labelText.text = name;
                LayoutRebuilder.ForceRebuildLayoutImmediate(_label);
            }

            // Below and to the right of the pointer, pulled back inside the screen at its edges.
            Vector2 pointer = Controls.GameInput.Instance.PointerPosition;
            Vector2 size = _label.rect.size * _label.lossyScale.x;
            float x = Mathf.Min(pointer.x + LabelOffset.x * _label.lossyScale.x, Screen.width - size.x);
            float y = Mathf.Max(pointer.y - LabelOffset.y * _label.lossyScale.y, size.y);
            _label.position = new Vector3(Mathf.Max(x, 0f), Mathf.Min(y, Screen.height), 0f); // an overlay canvas: pixels
        }

        private void BuildLabel()
        {
            // Over the interface: near its edge the label reaches across it. It takes no clicks.
            Canvas canvas = UI.PlainUi.Canvas("HoverLabel", null, LabelOrder, 600f, interactive: false);
            _labelCanvas = canvas.gameObject;
            _label = UI.PlainUi.Row("Label", canvas.transform, 0f, 0);
            _label.anchorMin = _label.anchorMax = Vector2.zero;
            _label.pivot = new Vector2(0f, 1f);
            var layout = _label.GetComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(4, 4, 2, 2);
            var fitter = _label.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var box = _label.gameObject.AddComponent<Image>();
            box.color = new Color(0.05f, 0.05f, 0.06f, 0.85f);
            box.raycastTarget = false;
            _labelText = UI.PlainUi.Label(_label, "", 8.5f, wrap: false);
            _labelText.overflowMode = TextOverflowModes.Overflow;
        }

        private void OnDisable()
        {
            _attackTarget = null;
            _groundLabels.Hide();
            if (_label) _label.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            _groundLabels.Dispose();
            if (_labelCanvas) Destroy(_labelCanvas);
        }
    }
}
