using System;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// A scene of its own for a prefab builder to make its objects in. A builder used to create them in
    /// whatever scene was open and destroy them once the prefab was saved — which left that scene marked
    /// as modified with nothing changed in it, and the Test Runner then stopped on "save the scene?"
    /// before an EditMode run. Use as the first line of a builder: <c>using var scratch = new BuilderScene();</c>
    /// </summary>
    internal sealed class BuilderScene : IDisposable
    {
        private readonly Scene _previous;
        private readonly Scene _scratch;

        public BuilderScene()
        {
            _previous = SceneManager.GetActiveScene();
            // An untitled scene is nobody's work, and the editor allows only one of them: build in it.
            if (string.IsNullOrEmpty(_previous.path)) return;
            _scratch = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(_scratch);
        }

        public void Dispose()
        {
            if (!_scratch.IsValid()) return;
            if (_previous.IsValid()) SceneManager.SetActiveScene(_previous);
            EditorSceneManager.CloseScene(_scratch, true); // thrown away, never saved
        }
    }
}
