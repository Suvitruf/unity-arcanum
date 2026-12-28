using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;

namespace Arcanum.Editor
{
    /// <summary>Imports the Modern skin’s Foundry sheet as named sprites with optional nine-slice borders.</summary>
    public sealed class FoundryAtlasImporter : AssetPostprocessor
    {
        private const string Output = "Assets/_Game/Art/UI/Modern/Foundry";
        internal const string ImagePath = Output + "/foundry.png";
        private const string ManifestPath = Output + "/foundry.json";
        private const int MaxSize = 2048;
        private const int PixelsPerUnit = 100;

        [JsonObject(ItemRequired = Required.Always)]
        private sealed class Manifest
        {
            public int Version { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
            public Slice[] Sprites { get; set; }
        }

        [JsonObject(ItemRequired = Required.Always)]
        private sealed class Slice
        {
            public string Name { get; set; }
            public int X { get; set; }
            public int Y { get; set; }
            public int W { get; set; }
            public int H { get; set; }
            public int Left { get; set; }
            public int Top { get; set; }
            public int Right { get; set; }
            public int Bottom { get; set; }

            public SpriteRect ToSpriteRect(int height)
            {
                return new SpriteRect
                {
                    name = Name,
                    // References survive repacking and changes in the order of the slices.
                    spriteID = new GUID(Hash128.Compute("Arcanum.UI.Foundry/" + Name).ToString()),
                    rect = new Rect(X, height - Y - H, W, H),
                    border = new Vector4(Left, Bottom, Right, Top),
                    alignment = SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                };
            }
        }

        private void OnPreprocessTexture()
        {
            if (assetPath != ImagePath) return;
            context.DependsOnSourceAsset(ManifestPath);
            Manifest manifest = ReadManifest(Output);
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = PixelsPerUnit;
            importer.maxTextureSize = MaxSize;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.sRGBTexture = true;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteGenerateFallbackPhysicsShape = false;
            importer.SetTextureSettings(settings);

            var factories = new SpriteDataProviderFactories();
            factories.Init();
            ISpriteEditorDataProvider provider = factories.GetSpriteEditorDataProviderFromObject(importer);
            provider.InitSpriteEditorDataProvider();
            SpriteRect[] rects = manifest.Sprites.Select(s => s.ToSpriteRect(manifest.Height)).ToArray();
            provider.SetSpriteRects(rects);
            provider.GetDataProvider<ISpriteNameFileIdDataProvider>()
                .SetNameFileIdPairs(rects.Select(r => new SpriteNameFileIdPair(r.name, r.spriteID)));
            provider.Apply();
        }

        private static Manifest ReadManifest(string directory)
        {
            string path = Path.Combine(directory, "foundry.json");
            var manifest = JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(path));
            if (manifest == null || manifest.Version != 1 || manifest.Sprites.Length == 0)
                throw new InvalidDataException($"Expected a non-empty Foundry version 1 sprite manifest at {path}.");
            int width = manifest.Width, height = manifest.Height;
            if (width <= 0 || height <= 0 || width > MaxSize || height > MaxSize)
                throw new InvalidDataException($"Invalid Foundry texture size {width}x{height}.");

            // Before the first import there is no Texture2D. Read the PNG's big-endian IHDR dimensions.
            using (var png = new BinaryReader(File.OpenRead(Path.Combine(directory, "foundry.png"))))
            {
                png.BaseStream.Position = 16;
                if (IPAddress.NetworkToHostOrder(png.ReadInt32()) != width || IPAddress.NetworkToHostOrder(png.ReadInt32()) != height)
                    throw new InvalidDataException($"Foundry PNG dimensions differ from {path}. Export both files together.");
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bounds = new List<RectInt>();
            foreach (Slice s in manifest.Sprites)
            {
                if (s == null || string.IsNullOrWhiteSpace(s.Name) || !names.Add(s.Name))
                    throw new InvalidDataException($"Missing or duplicate sprite name '{s?.Name}' in {path}.");
                if (s.W <= 0 || s.H <= 0 || s.X < 0 || s.Y < 0 || s.X > width - s.W || s.Y > height - s.H)
                    throw new InvalidDataException($"Sprite '{s.Name}' crosses the texture edge in {path}.");
                if (s.Left < 0 || s.Right < 0 || s.Top < 0 || s.Bottom < 0 || s.Left >= s.W - s.Right || s.Top >= s.H - s.Bottom)
                    throw new InvalidDataException($"Invalid nine-slice borders for '{s.Name}' in {path}.");

                var rect = new RectInt(s.X, s.Y, s.W, s.H);
                if (bounds.Any(other => other.Overlaps(rect)))
                    throw new InvalidDataException($"Sprite '{s.Name}' overlaps another slice in {path}.");
                bounds.Add(rect);
            }
            return manifest;
        }

        [MenuItem("Arcanum/UI/Modern/Foundry/Reimport and Verify")]
        public static void ReimportAndVerify()
        {
            AssetDatabase.ImportAsset(ManifestPath, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.ImportAsset(ImagePath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            Debug.Log($"Foundry verified {Verify()} sprites in {ImagePath}.");
        }

        public static int Verify()
        {
            Manifest manifest = ReadManifest(Output);
            var image = AssetDatabase.LoadAssetAtPath<Texture2D>(ImagePath);
            if (!image || image.width != manifest.Width || image.height != manifest.Height || image.mipmapCount != 1 || image.filterMode != FilterMode.Bilinear)
                throw new InvalidDataException($"Expected an unscaled {manifest.Width}x{manifest.Height} Foundry texture with bilinear filtering and no mipmaps.");

            var sprites = AssetDatabase.LoadAllAssetsAtPath(ImagePath).OfType<Sprite>().ToDictionary(s => s.name);
            if (sprites.Count != manifest.Sprites.Length)
                throw new InvalidDataException($"Expected {manifest.Sprites.Length} Foundry sprites, imported {sprites.Count}.");
            foreach (Slice slice in manifest.Sprites)
            {
                SpriteRect rect = slice.ToSpriteRect(manifest.Height);
                if (!sprites.TryGetValue(slice.Name, out Sprite sprite) || sprite.rect != rect.rect || sprite.border != rect.border ||
                    sprite.GetSpriteID() != rect.spriteID || sprite.pixelsPerUnit != PixelsPerUnit || sprite.pivot != rect.rect.size * 0.5f)
                    throw new InvalidDataException($"Foundry sprite '{slice.Name}' does not match the manifest or its import settings.");
            }
            return sprites.Count;
        }

        [MenuItem("Arcanum/UI/Modern/Foundry/Export and Reimport")]
        public static void ExportAndReimport()
        {
            string root = Path.GetFullPath(".").Replace('\\', '/');
            string staging = root + "/Temp/Foundry-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(staging);
            try
            {
                Export(root, staging);
                ReadManifest(staging);
                Directory.CreateDirectory(Output);
                File.Copy(staging + "/foundry.png", ImagePath, true);
                File.Copy(staging + "/foundry.json", ManifestPath, true);
            }
            finally
            {
                Directory.Delete(staging, true);
            }
            ReimportAndVerify();
        }

        private static void Export(string root, string staging)
        {
            string executable = Environment.GetEnvironmentVariable("ASEPRITE");
            if (string.IsNullOrWhiteSpace(executable))
            {
                string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Aseprite", "Aseprite.exe");
                executable = File.Exists(installed) ? installed : "aseprite";
            }

            var start = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = root,
                Arguments = $"-b \"{root}/Art/Foundry.aseprite\" --script-param \"output={staging}\" --script \"{root}/tools/export-foundry.lua\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            using var process = Process.Start(start);
            var errors = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(60000))
            {
                process.Kill();
                throw new TimeoutException("Aseprite did not finish exporting Foundry within one minute.");
            }
            if (process.ExitCode != 0 || !File.Exists(staging + "/foundry.json") || !File.Exists(staging + "/foundry.png"))
                throw new InvalidOperationException($"Foundry export failed (Aseprite exit code {process.ExitCode}). {errors.Result} {output.Result}");
        }
    }
}
