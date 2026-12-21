using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace Arcanum.Editor
{
    /// <summary>
    /// Builds the Android development package from the editor: one menu item for a device (ARM64) and
    /// one for the emulator (x86-64, which the desktop emulator images run natively; OpenGL ES alone,
    /// because a development build crashes on the emulator's Vulkan while naming its objects for the
    /// debugger — <c>vk::DebugToolsUtils::SetVkDebugObjectName</c>, seen on emulator 35.4 with the
    /// Android 16 image). The build takes the
    /// project's scene list, which must start with the data gate (<c>DataBootSceneBuilder</c>), and
    /// writes the package and a short result file under <c>Builds/Android/</c> — the result file is what
    /// a script watching the build reads. Only offered while Android is the active build target: asking
    /// for an Android build from another target would re-import the whole project.
    /// </summary>
    public static class AndroidBuild
    {
        public const string OutputFolder = "Builds/Android";
        public const string ResultFile = OutputFolder + "/build-result.txt";

        private const string DeviceMenu = "Arcanum/Build/Android development APK (device, ARM64)";
        private const string EmulatorMenu = "Arcanum/Build/Android development APK (emulator, x86-64)";
        private const string GateScene = "DataBoot";

        [MenuItem(DeviceMenu)]
        public static void BuildForDevice() => Build(AndroidArchitecture.ARM64, "arcanum-arm64.apk", null);

        [MenuItem(EmulatorMenu)]
        public static void BuildForEmulator()
            => Build(AndroidArchitecture.X86_64, "arcanum-x86_64.apk", new[] { GraphicsDeviceType.OpenGLES3 });

        [MenuItem(DeviceMenu, true)]
        [MenuItem(EmulatorMenu, true)]
        private static bool IsAndroidTarget() => EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;

        /// <param name="graphics">The graphics APIs of this build, or null for the project's own.</param>
        private static void Build(AndroidArchitecture architecture, string fileName, GraphicsDeviceType[] graphics)
        {
            Directory.CreateDirectory(OutputFolder);
            if (File.Exists(ResultFile)) File.Delete(ResultFile);

            string problem = Problem();
            if (problem != null)
            {
                Finish($"result=Refused\n{problem}");
                return;
            }

            AndroidArchitecture previous = PlayerSettings.Android.targetArchitectures;
            bool wasBundle = EditorUserBuildSettings.buildAppBundle;
            bool wasAutoGraphics = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android);
            GraphicsDeviceType[] previousGraphics = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            try
            {
                PlayerSettings.Android.targetArchitectures = architecture;
                if (graphics != null)
                {
                    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, graphics);
                }
                EditorUserBuildSettings.buildAppBundle = false;
                var options = new BuildPlayerOptions
                {
                    scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                    locationPathName = OutputFolder + "/" + fileName,
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    options = BuildOptions.Development,
                };
                Finish(Describe(BuildPipeline.BuildPlayer(options)));
            }
            catch (Exception e)
            {
                Finish($"result=Exception\n{e}");
            }
            finally
            {
                PlayerSettings.Android.targetArchitectures = previous;
                if (graphics != null)
                {
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, previousGraphics);
                    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, wasAutoGraphics);
                }
                EditorUserBuildSettings.buildAppBundle = wasBundle;
            }
        }

        /// <summary>Why the build cannot start, or null.</summary>
        private static string Problem()
        {
            if (!IsAndroidTarget())
                return "Android is not the active build target. Switch to it in Build Profiles first (a long re-import).";
            EditorBuildSettingsScene first = EditorBuildSettings.scenes.FirstOrDefault(scene => scene.enabled);
            if (first == null || Path.GetFileNameWithoutExtension(first.path) != GateScene)
                return "The scene list does not start with the data gate. Run Arcanum/Scenes/Create Data Boot Scene.";
            return null;
        }

        private static string Describe(BuildReport report)
        {
            BuildSummary summary = report.summary;
            var text = new StringBuilder();
            text.AppendLine($"result={summary.result}");
            text.AppendLine($"output={summary.outputPath}");
            text.AppendLine($"size={summary.totalSize} time={summary.totalTime} errors={summary.totalErrors} warnings={summary.totalWarnings}");
            foreach (BuildStep step in report.steps)
            {
                foreach (BuildStepMessage message in step.messages)
                {
                    if (message.type == LogType.Error || message.type == LogType.Exception)
                        text.AppendLine($"[{step.name}] {message.content}");
                }
            }
            return text.ToString();
        }

        private static void Finish(string result)
        {
            File.WriteAllText(ResultFile, result);
            Debug.Log($"Android build: {result}");
        }
    }
}
