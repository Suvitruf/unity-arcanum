using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The engine's sleep / wait menu (sleep_ui.c: window art 565 below the clock, eight rows of a small
    /// button and a label). The world decides which rows there are and what choosing one does; this only
    /// shows them. Built by <c>InterfaceHudBuilder</c>.
    /// </summary>
    public sealed class RestMenu : MonoBehaviour
    {
        [SerializeField] private Button[] Rows = new Button[8];
        [SerializeField] private TMP_Text[] Labels = new TMP_Text[8];

        private Action<int> _chosen;
        private bool _isWired;

        public bool IsOpen => gameObject.activeSelf;

        /// <summary>Shows the menu with one row per label; rows beyond the labels are hidden (the wait
        /// menu has no "until healed").</summary>
        public void Show(IReadOnlyList<string> labels, Action<int> chosen)
        {
            Wire();
            _chosen = chosen;
            for (int i = 0; i < Rows.Length; i++)
            {
                bool used = labels != null && i < labels.Count;
                if (Rows[i]) Rows[i].gameObject.SetActive(used);
                if (Labels[i])
                {
                    Labels[i].gameObject.SetActive(used);
                    if (used) Labels[i].text = labels[i];
                }
            }

            gameObject.SetActive(true);
        }

        public void Hide()
        {
            _chosen = null;
            gameObject.SetActive(false);
        }

        private void Wire()
        {
            if (_isWired) return;
            _isWired = true;
            for (int i = 0; i < Rows.Length; i++)
            {
                int row = i;
                if (Rows[i]) Rows[i].onClick.AddListener(() => _chosen?.Invoke(row));
            }
        }
    }
}
