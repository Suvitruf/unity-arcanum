using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Arcanum.Editor
{
    /// <summary>
    /// Creates the data-boot scene (<c>Assets/_Game/Scenes/DataBoot.unity</c>) — the first scene of a
    /// build: the player supplies their own Arcanum .dat files there (browser upload on WebGL, folder on
    /// desktop/Android), and it loads the game scene once the required set resolves
    /// (<c>DataGateController</c>). Also registers [DataBoot, ArcanumSector] as the build's scene list, so
    /// a player build always boots through the gate. Re-runnable.
    /// </summary>
    public static class DataBootSceneBuilder
    {
        private const string ScenePath = "Assets/_Game/Scenes/DataBoot.unity";
        private const string GameScenePath = "Assets/_Game/Scenes/ArcanumSector.unity";

        [MenuItem("Arcanum/Scenes/Create Data Boot Scene")]
        public static void Create()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera");
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.05f, 0.07f);
            camGo.tag = "MainCamera";

            // Unique name — the WebGL picker targets this GameObject via SendMessage.
            var gate = new GameObject("DataGate");
            gate.AddComponent<Arcanum.Runtime.Boot.DataGateController>();

            EditorSceneManager.SaveScene(scene, ScenePath);

            var scenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(ScenePath, true),
                new EditorBuildSettingsScene(GameScenePath, true),
            };
            EditorBuildSettings.scenes = scenes.ToArray();

            Debug.Log($"DataBoot scene saved to {ScenePath}; build scene list = [DataBoot, ArcanumSector].");
        }
    }
}
