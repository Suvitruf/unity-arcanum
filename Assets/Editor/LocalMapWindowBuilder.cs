using System.IO;
using Arcanum.Runtime.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the town-map window prefab — engine <c>wmap_ui.c</c> TOWN mode — on the shared map frame
    /// (<see cref="MapWindowChrome"/>). The viewport holds one RawImage the window draws the town map
    /// into and an overlay for the crosses, waypoints and the route. See <see cref="LocalMapWindow"/>;
    /// registered through the skin catalog. Re-run: Arcanum/UI/Create Local Map Window Prefab.
    /// </summary>
    public static class LocalMapWindowBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/LocalMapWindow.prefab";

        [MenuItem("Arcanum/UI/Create Local Map Window Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            MapWindowChrome.Parts parts = MapWindowChrome.Build("LocalMapWindow");

            GameObject map = MapWindowChrome.Child("Map", parts.Viewport, typeof(RawImage));
            MapWindowChrome.Stretch((RectTransform)map.transform);
            var mapImage = map.GetComponent<RawImage>();

            // Markers are placed in map pixels from the viewport's top-left corner (y down).
            var overlay = (RectTransform)MapWindowChrome.Child("Overlay", parts.Viewport, typeof(RectTransform)).transform;
            MapWindowChrome.Stretch(overlay);

            MapWindowChrome.AddNavigation(ref parts);

            var window = parts.Root.AddComponent<LocalMapWindow>();
            var so = new SerializedObject(window);
            so.FindProperty("MapImage").objectReferenceValue = mapImage;
            so.FindProperty("Overlay").objectReferenceValue = overlay;
            so.FindProperty("CoordX").objectReferenceValue = parts.CoordX;
            so.FindProperty("CoordY").objectReferenceValue = parts.CoordY;
            so.FindProperty("MapViewButton").objectReferenceValue = parts.MapViewButton;
            so.FindProperty("ContinentButton").objectReferenceValue = parts.ContinentButton;
            so.FindProperty("TravelButton").objectReferenceValue = parts.TravelButton;
            so.FindProperty("LensButton").objectReferenceValue = parts.LensButton;
            so.FindProperty("NavigateButton").objectReferenceValue = parts.NavigateButton;
            so.ApplyModifiedPropertiesWithoutUndo();

            Directory.CreateDirectory(Dir);
            PrefabUtility.SaveAsPrefabAsset(parts.Root, Path);
            Object.DestroyImmediate(parts.Root);
            AssetDatabase.Refresh();
            Debug.Log($"Created {Path}.");
        }
    }
}
