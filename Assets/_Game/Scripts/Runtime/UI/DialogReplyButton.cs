using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    // tc.c highlights the text and commits on left press. The release can already be over
    // the next node, so it must never deliver a second pick.
    public sealed class DialogReplyButton : Button
    {
        private TMP_Text _label;

        protected override void Awake()
        {
            base.Awake();
            _label = GetComponentInChildren<TMP_Text>(true);
        }

        public override void OnPointerEnter(PointerEventData eventData)
        {
            base.OnPointerEnter(eventData);
            if (_label && IsInteractable()) _label.color = Color.yellow;
        }

        public override void OnPointerExit(PointerEventData eventData)
        {
            base.OnPointerExit(eventData);
            if (_label) _label.color = Color.white;
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !IsActive() || !IsInteractable()) return;
            onClick.Invoke();
        }

        public override void OnPointerClick(PointerEventData eventData) { }
    }
}
