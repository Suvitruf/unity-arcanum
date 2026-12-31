using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Runtime.Character;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Optional turn-order strip below the HUD's top bar: one cell per living combatant in initiative order,
    /// rotated so the CURRENT actor is first — order number, avatar (the critter's live world sprite)
    /// and action points (the actor's live pool; upcoming combatants show the pool they'll receive,
    /// max(5, SPEED)). Visible only during a turn-based fight. The component stays active on its holder
    /// and drives the panel child; cells rebuild only when the order/turn/AP signature changes.
    /// </summary>
    public sealed class TurnOrderBar : MonoBehaviour
    {
        private const int CellW = 56, CellH = 46, Pad = 4;
        private const int MaxCells = 8;

        // The world and the health bars over the heads go on under the strip: they must not show through it.
        private static readonly Color CurrentColor = new Color(0.42f, 0.32f, 0.08f, 1f);
        private static readonly Color CellColor = new Color(0.1f, 0.1f, 0.11f, 1f);

        [SerializeField] private GameObject _panel; // the strip background (builder-placed, hidden by default)

        [Inject] private World.ArcanumSectorDemo _demo;

        private readonly List<GameObject> _cells = new List<GameObject>();
        private readonly (Critter Actor, int Ap)[] _shown = new (Critter, int)[MaxCells];
        private int _shownCount = -1;

        private void Update()
        {
            Combat.CombatManager cm = _demo ? _demo.Combat : null;
            bool show = cm != null && cm.TurnBasedActive && _demo.Gameplay.ExtraCombatHud;
            if (_panel && _panel.activeSelf != show)
            {
                _panel.SetActive(show);
                System.Array.Clear(_shown, 0, _shown.Length);
                _shownCount = -1;
            }
            if (!show || !_panel) return;

            IReadOnlyList<Critter> order = cm.Combatants;
            int cur = IndexOf(order, cm.Current);
            int count = 0;

            // Rebuild only when something the strip shows actually changed (turn, membership, AP).
            bool changed = false;
            for (int i = 0; i < order.Count && count < MaxCells; i++)
            {
                Critter c = order[(cur + i) % order.Count];
                if (!c.Body || c.Body.IsDead) continue; // the engine keeps the bodies near by in its list and passes them over
                int ap = ApFor(cm, c, i == 0);
                if (_shown[count].Actor != c || _shown[count].Ap != ap) changed = true;
                _shown[count++] = (c, ap);
            }
            if (!changed && count == _shownCount) return;
            if (count < _shownCount) System.Array.Clear(_shown, count, _shownCount - count);
            _shownCount = count;

            foreach (GameObject cell in _cells) if (cell) Destroy(cell);
            _cells.Clear();

            for (int i = 0; i < count; i++)
                _cells.Add(MakeCell(i, _shown[i].Actor, _shown[i].Ap));
            // Shrink the backdrop to the cells so a duel doesn't sit in a huge empty strip.
            ((RectTransform)_panel.transform).sizeDelta = new Vector2(Pad + count * (CellW + Pad), CellH + 2 * Pad);
        }

        // The actor spends its live pool; everyone queued shows what their turn will hand them.
        private static int ApFor(Combat.CombatManager cm, Critter c, bool isCurrent)
            => isCurrent ? cm.ActionPoints : Combat.CombatManager.TurnAp(c);

        private static int IndexOf(IReadOnlyList<Critter> order, Critter c)
        {
            for (int i = 0; i < order.Count; i++)
                if (order[i] == c) return i;
            return 0;
        }

        private GameObject MakeCell(int slot, Critter c, int ap)
        {
            bool current = slot == 0;
            var go = new GameObject($"Cell{slot}", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(_panel.transform, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(CellW, CellH);
            rt.anchoredPosition = new Vector2(Pad + slot * (CellW + Pad), -Pad);

            var bg = go.AddComponent<Image>();
            bg.color = current ? CurrentColor : CellColor;
            bg.raycastTarget = false;

            Text(rt, "Num", (slot + 1).ToString(), 9, TextAlignmentOptions.TopLeft,
                current ? new Color(1f, 0.9f, 0.4f) : new Color(0.8f, 0.8f, 0.8f),
                new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector4(3f, 1f, 0f, 0f));

            // Avatar: the critter's CURRENT world sprite (paper-doll pose at rebuild time).
            Sprite sprite = c?.Body && c.Body.View ? c.Body.View.sprite : null;
            var avGo = new GameObject("Avatar", typeof(RectTransform));
            var avRt = (RectTransform)avGo.transform;
            avRt.SetParent(rt, false);
            avRt.anchorMin = avRt.anchorMax = new Vector2(0.5f, 1f);
            avRt.pivot = new Vector2(0.5f, 1f);
            avRt.sizeDelta = new Vector2(30f, 30f);
            avRt.anchoredPosition = new Vector2(0f, -2f);
            var av = avGo.AddComponent<Image>();
            av.sprite = sprite;
            av.preserveAspect = true;
            av.enabled = sprite;
            av.raycastTarget = false;

            Text(rt, "Ap", $"{ap} AP", 10, TextAlignmentOptions.Bottom,
                current ? new Color(0.6f, 1f, 0.6f) : Color.white,
                Vector2.zero, Vector2.one, new Vector4(0f, 1f, 0f, 0f));
            return go;
        }

        private static void Text(RectTransform parent, string name, string text, float size,
            TextAlignmentOptions align, Color color, Vector2 anchorMin, Vector2 anchorMax, Vector4 margin)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var t = go.AddComponent<TextMeshProUGUI>();
            t.text = text;
            t.fontSize = size;
            t.alignment = align;
            t.color = color;
            t.margin = margin;
            t.raycastTarget = false;
        }
    }
}
