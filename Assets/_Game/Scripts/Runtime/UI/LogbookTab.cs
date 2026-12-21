using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>A logbook section tab (engine <c>logbook_ui_tab_buttons</c>): clicking it switches the open
    /// <see cref="LogbookWindow"/> to its <see cref="LogbookSection"/>.</summary>
    [RequireComponent(typeof(Button))]
    public sealed class LogbookTab : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, ISubmitHandler
    {
        [Tooltip("Which logbook section this tab selects.")]
        public LogbookSection Section;

        private LogbookWindow _window;

        private void Awake()
        {
            _window = GetComponentInParent<LogbookWindow>(true);
        }

        public void OnPointerEnter(PointerEventData eventData) => _window.HoverTab(Section);
        public void OnPointerExit(PointerEventData eventData) => _window.LeaveTab(Section);

        public void OnSubmit(BaseEventData eventData) => _window.ShowTab((int)Section);

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) _window.ShowTab((int)Section);
        }
    }
}
