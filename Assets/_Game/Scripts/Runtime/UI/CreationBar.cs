using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>The two arrows, back and on, under a window that is a page of making a character (<c>BackBut</c> 323 and
    /// <c>NextBut</c> 321 of the original). Made for the time of the page, so the prefab of the window stays as it is.</summary>
    internal static class CreationBar
    {
        private const int BackArt = 323, NextArt = 321;

        public static GameObject Make(Transform window, UiSpriteProvider sprites, UnityAction onBack, UnityAction onNext)
        {
            var bar = new GameObject("ChargenBar", typeof(RectTransform));
            var rect = (RectTransform)bar.transform;
            rect.SetParent(window, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(800f, 56f);
            rect.anchoredPosition = Vector2.zero; // directly under the window
            bar.AddComponent<Image>().color = new Color(0.09f, 0.06f, 0.04f, 0.92f);
            AddArrow(rect, "Back", sprites.GetInterfaceSprite(BackArt), -360f, onBack);
            AddArrow(rect, "Next", sprites.GetInterfaceSprite(NextArt), 360f, onNext);
            return bar;
        }

        private static void AddArrow(RectTransform bar, string name, Sprite picture, float x, UnityAction onClick)
        {
            var arrow = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)arrow.transform;
            rect.SetParent(bar, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(62f, 48f);
            rect.anchoredPosition = new Vector2(x, 0f);
            var image = arrow.AddComponent<Image>();
            if (picture) image.sprite = picture;
            var button = arrow.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);
        }
    }
}
