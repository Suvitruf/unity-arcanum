using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// A button of an engine window (tig <c>button.c</c>): an art whose frame follows the state —
    /// frame 0 at rest, frame 1 while pressed, frame 2 with the pointer inside, a frame the art lacks
    /// being frame 0 (:263-272) — with the engine's two sounds, 3000 going down and 3001 coming up
    /// (<c>intgame_button_create</c>, intgame.c:1439-1440).
    ///
    /// It reports the press and the release apart, because the engine's windows act on one or the
    /// other: a page arrow turns the page as the button goes down, COMBINE combines as it comes up.
    /// A latched button is the chosen one of a radio group (the book's discipline tabs): it stays on
    /// its pressed frame, ignores the pointer and a further press, and makes no sound coming up
    /// (button.c:497-500).
    /// </summary>
    [RequireComponent(typeof(Image), typeof(UiSpriteRef))]
    public sealed class UiArtButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler,
        IPointerExitHandler
    {
        [Tooltip("One of a radio group: a press latches it, and it makes no release sound.")]
        public bool IsRadio;

        /// <summary>The button went down (left button; a latched one does not report).</summary>
        public event Action Pressed;

        /// <summary>The button came up with the pointer still on it.</summary>
        public event Action Released;

        /// <summary>The pointer came onto (<c>true</c>) or left (<c>false</c>) the button.</summary>
        public event Action<bool> Hovered;

        private const int Rest = 0, Down = 1, Inside = 2;

        private Image _image;
        private UiSpriteProvider _sprites;
        private GameEvents _events;
        private string _artPath;
        private bool _isLatched, _isDown, _isInside;

        /// <summary>The chosen button of its radio group.</summary>
        public bool IsLatched => _isLatched;

        /// <summary>Gives the button its art source and its sounds; the art is the one its
        /// <see cref="UiSpriteRef"/> names.</summary>
        public void Bind(UiSpriteProvider sprites, GameEvents events)
        {
            _sprites = sprites;
            _events = events;
            _image = GetComponent<Image>();
            _artPath = GetComponent<UiSpriteRef>().ArtPath;
            Show();
            if (_image.sprite) _image.SetNativeSize();
        }

        /// <summary>Holds the button on its pressed frame, or lets it go
        /// (<c>tig_button_state_change</c> to PRESSED / RELEASED).</summary>
        public void SetLatched(bool on)
        {
            if (_isLatched == on) return;
            _isLatched = on;
            Show();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || _isLatched) return;
            _isDown = !IsRadio;
            Show(Down);
            _events?.Ui.Raise(UiSound.ButtonClick);
            Pressed?.Invoke();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !_isDown) return;
            _isDown = false;
            Show();
            if (!_isInside) return; // let go somewhere else: nothing happened
            _events?.Ui.Raise(UiSound.ButtonRelease);
            Released?.Invoke();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _isInside = true;
            Show();
            Hovered?.Invoke(true);
        }

        public void OnPointerExit(PointerEventData eventData) => Leave();

        // A button that goes away with its window sends no "pointer left" (tig_button_destroy only
        // forgets the hover, button.c:172-174): the answer the book has just given is not wiped by
        // closing the book with the pointer on COMBINE.
        private void OnDisable()
        {
            _isDown = false;
            _isInside = false;
            Show();
        }

        private void Leave()
        {
            if (!_isInside) return;
            _isInside = false;
            Show();
            Hovered?.Invoke(false);
        }

        private void Show() => Show(_isLatched || (_isDown && _isInside) ? Down : _isInside ? Inside : Rest);

        private void Show(int state)
        {
            if (!_image || _sprites == null) return;
            Sprite sprite = _sprites.GetButtonSprite(_artPath, state);
            if (sprite) _image.sprite = sprite;
        }
    }
}
