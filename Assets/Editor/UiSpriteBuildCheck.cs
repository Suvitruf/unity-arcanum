using System.Collections.Generic;
using System.Linq;
using Arcanum.Runtime.UI;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Belt-and-suspenders licence guard: before a build, warns if any <see cref="UiSpriteRef"/>'s Image
    /// has a <em>serialized</em> (persistent-asset) sprite — original art must never be baked. The editor
    /// preview uses non-asset runtime sprites that serialize as null, so this is normally empty; it only
    /// catches a sprite someone dragged onto the Image by hand.
    /// </summary>
    public sealed class UiSpriteBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var offenders = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null) continue;

                foreach (UiSpriteRef r in go.GetComponentsInChildren<UiSpriteRef>(true))
                {
                    var img = r.GetComponent<Image>();
                    if (img != null && img.sprite != null && AssetDatabase.Contains(img.sprite))
                        offenders.Add($"{path} :: {r.name}");
                }
            }

            if (offenders.Count > 0)
                Debug.LogWarning(
                    $"[Arcanum] {offenders.Count} UiSpriteRef Image(s) have a baked sprite asset — original art " +
                    "must not ship. Clear the Image's Sprite field (the runtime binder fills it from the install):\n  " +
                    string.Join("\n  ", offenders.Take(50)));
        }
    }
}
