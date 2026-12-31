using ApanasikDI;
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
        [Inject] private Controls.GameInput _input;
        [Inject] private Controls.InputMap _keys;
        [Inject] private Targeting _targeting;
        [Inject] private PointerTargets _targets;

        // tig mouse.c:218: the pointer is idle once it has not moved for more than this.
        private const float RestSeconds = 0.035f;

        public Camera Cam;
        [Tooltip("The world the examine scripts run in, and whose combat mode narrows what can be pointed at.")]
        public ArcanumSectorDemo Demo;
        [Tooltip("Sprite colour multiplier applied to the hovered object.")]
        public Color HighlightTint = new Color(1f, 0.86f, 0.45f);

        private const int LabelOrder = 20; // canvas order: over the interface (0)
        // From the pointer, in 800×600 units: clear of the pointer's art, which reaches 26 to the right
        // of its hot spot (cursor.art 24x27, skillcur.art 26x33).
        private static readonly Vector2 LabelOffset = new Vector2(28f, 6f);

        private WorldState World => Demo ? Demo.World : null;
        public WorldObject SpellHighlight { get; set; }
        internal WorldObject PortraitHighlight { get; set; }
        private WorldObject _hot;
        private GameObject _labelCanvas;
        private RectTransform _label;
        private TMP_Text _labelText;
        private string _labelName;
        private readonly UI.GroundItemLabels _groundLabels = new UI.GroundItemLabels();
        private Vector2 _restingAt;
        private float _movedAt;
        private bool _isExamined;  // this rest has had its look
        private bool _isDescribed; // the message window may be showing a thing the pointer was on
        private PointerMode _pointerMode;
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

        // The interface's modes as the action point bar tells them apart: the click's cost, four points twice, nothing.
        private enum PointerMode { Main, Spell, Skill, Other }

        private PointerMode ShownMode(AimMode aimed)
        {
            switch (aimed)
            {
                case AimMode.Spell: return PointerMode.Spell;
                case AimMode.Skill:
                case AimMode.Repair: return PointerMode.Skill;
                case AimMode.None: return Demo && Demo.HasOpenWindows ? PointerMode.Other : PointerMode.Main;
                default: return PointerMode.Other;
            }
        }

        private void Update()
        {
            if (!Cam || World == null) return;

            // Suppress world hover/tooltip when the cursor is over the HUD/UI (same guard as click-to-move) — so
            // a HUD button doesn't show a world object's tooltip behind it. Clearing _hot also hides the name label.
            bool offWorld = !_input.PointerPresent || Controls.PointerUi.IsOverUi(_input);
            // With a window open the world is not looked at (the engine is in none of its world modes).
            WorldObject speaker = Demo ? Demo.DialogSpeaker : null;
            bool nothing = speaker || offWorld || (Demo && Demo.HasOpenWindows);
            bool leftAlt = _input.KeyHeld(KeyCode.LeftAlt), rightAlt = _input.KeyHeld(KeyCode.RightAlt);
            AimMode aimed = _targeting.Mode;
            bool main = aimed == AimMode.None;
            WorldObject best = null;
            if (!nothing)
            {
                Vector3 point = Cam.ScreenToWorldPoint(_input.PointerPosition);
                best = main ? _targets.InMainMode(point, leftAlt || rightAlt) : _targets.InAim(point, leftAlt || rightAlt);
            }
            if (main && best && best == _hot && (_leftAlt != leftAlt || _rightAlt != rightAlt))
                Demo.PreviewActionPointsOn(best);
            _leftAlt = leftAlt;
            _rightAlt = rightAlt;

            if (speaker) best = speaker;
            else if (SpellHighlight) best = SpellHighlight;
            else if (PortraitHighlight) best = PortraitHighlight;
            Vector2 at = _input.PointerPosition;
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
            PointerMode shown = ShownMode(aimed);
            if (shown != _pointerMode)
            {
                if (Demo && (_pointerMode == PointerMode.Spell || _pointerMode == PointerMode.Skill)) Demo.PreviewAimCost();
                _pointerMode = shown;
                if (shown != PointerMode.Other) Look();
            }

            // A change of the hovered creature's health or fatigue describes it afresh, and asks afresh
            // what the click costs (intgame_refresh_health_bar 0x5571C0 → sub_57CCF0).
            if (best && best == _hot && _isExamined && Wounds(best) != _hotWounds) Look();

            // sub_553A70 restores the attack description once when leaving an object for bare ground.
            bool release = moved && _attackTarget && _hot && !best && !nothing;
            if (best != _hot)
            {
                if (_hot && _hot.View) _hot.View.color = _hot.StateTint; // a spell may have changed it meanwhile
                _hot = best;
                if (_hot && _hot.View)
                    _hot.View.color = _hot.StateTint * HighlightTint;

            }

            // On empty ground the message window is wiped; on a thing it is filled when the pointer
            // rests. Off the world — on the interface — it keeps what it says (intgame.c sub_553A70
            // does nothing when the pointer is not over the world's window).
            if (!_hot && !offWorld && _isDescribed && !_attackTarget) ClearDescription();

            if (!speaker && !SpellHighlight && !PortraitHighlight && !_isExamined && Time.unscaledTime - _movedAt >= RestSeconds)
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
            if (Demo) Demo.ExamineUnderPointer(obj);
        }

        private void ClearDescription()
        {
            _isDescribed = false;
            if (Demo) Demo.ClearExamined();
        }

        // ── the name at the cursor (ours — the engine names the object in the message window only) ────

        private void LateUpdate()
        {
            bool labeled = false;
            if (World != null && Cam && Demo.Gameplay.GroundItemLabels
                && _input.GroundItemLabelsHeld
                && _keys.TopContext == Controls.InputContext.Gameplay && !_keys.IsCapturing
                && !Demo.IsUiOpen && !Demo.IsChangingMap && !Demo.Travel.IsActive)
                labeled = _groundLabels.Show(World.GroundItems, Cam, _hot);
            else _groundLabels.Hide();

            // The one who speaks stays the hot thing for the whole talk, wherever the pointer is.
            bool speaking = _hot && _hot == Demo.DialogSpeaker;
            string name = _hot && !labeled && !speaking ? _hot.EffectiveName : null;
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
            Vector2 pointer = _input.PointerPosition;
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
