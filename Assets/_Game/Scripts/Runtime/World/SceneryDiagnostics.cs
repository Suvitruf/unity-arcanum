using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Before/after profiler for the per-GameObject scenery / wall / door / roof layers — the ones a future
    /// <c>RenderSprite</c> migration would replace. It captures the two costs that matter for that comparison:
    /// <list type="bullet">
    /// <item><b>Load</b> — wall-clock time + heap delta to build each layer (the synchronous <c>RenderObjects</c> /
    ///   <c>RenderRoofs</c> pass), accumulated across all sector builds.</item>
    /// <item><b>Steady state</b> — live <see cref="SpriteRenderer"/> / GameObject counts in those layers, the
    ///   current frame time, and (in the editor) draw calls / batches / set-pass calls.</item>
    /// </list>
    /// Press <b>F9</b> in play mode to log a snapshot. Take one now for a baseline and one after a change to compare.
    /// </summary>
    public static class SceneryDiagnostics
    {
        private struct Acc { public double Millis; public long Bytes; public int Builds; }

        private static readonly Dictionary<string, Acc> Totals = new Dictionary<string, Acc>();

        /// <summary>Times + measures the GC allocation of one build pass; accumulates it under <paramref name="label"/>.
        /// Use as <c>using var _ = SceneryDiagnostics.Measure("Objects");</c> around a layer build.</summary>
        public readonly struct Scope : IDisposable
        {
            private readonly string _label;
            private readonly long _bytes0;
            private readonly long _ticks0;

            public Scope(string label)
            {
                _label = label;
                _bytes0 = GC.GetTotalMemory(false);
                _ticks0 = Stopwatch.GetTimestamp();
            }

            public void Dispose()
            {
                double ms = (Stopwatch.GetTimestamp() - _ticks0) * 1000.0 / Stopwatch.Frequency;
                long bytes = GC.GetTotalMemory(false) - _bytes0; // rough heap delta (a GC mid-build can skew it)
                Totals.TryGetValue(_label, out Acc a);
                a.Millis += ms;
                a.Bytes += bytes > 0 ? bytes : 0;
                a.Builds++;
                Totals[_label] = a;
            }
        }

        public static Scope Measure(string label) => new Scope(label);

        /// <summary>Clears the accumulated build timings (call before a fresh measurement run).</summary>
        public static void ResetAccumulators() => Totals.Clear();

        /// <summary>Active SpriteRenderers + total GameObjects under children named <paramref name="childName"/>
        /// across every sector root. Allocates — intended for an on-demand snapshot, not per-frame.</summary>
        public static (int renderers, int gameObjects) CountLayer(IList<Transform> sectorRoots, string childName)
        {
            int renderers = 0, gameObjects = 0;
            foreach (Transform root in sectorRoots)
            {
                if (root == null) continue;
                Transform layer = root.Find(childName);
                if (layer == null) continue;
                renderers += layer.GetComponentsInChildren<SpriteRenderer>(true).Length;
                gameObjects += layer.GetComponentsInChildren<Transform>(true).Length; // includes the layer node + any child nodes
            }
            return (renderers, gameObjects);
        }

        /// <summary>Builds the human-readable snapshot. <paramref name="perTypeCounts"/> is the caller's last-load
        /// tally (walls/scenery/…), and <paramref name="sectorRoots"/> the loaded sector root transforms.</summary>
        public static string Snapshot(IList<Transform> sectorRoots, string perTypeCounts)
        {
            (int objR, int objG) = CountLayer(sectorRoots, "Objects");
            (int roofR, int roofG) = CountLayer(sectorRoots, "Roofs");
            (int mobR, _) = CountLayer(sectorRoots, "Mobiles");
            (int tileR, _) = CountLayer(sectorRoots, "Tiles");

            var sb = new StringBuilder();
            sb.AppendLine("===== Scenery / wall / door / roof diagnostics =====");
            sb.AppendLine($"Sectors loaded:        {sectorRoots.Count}");
            sb.AppendLine($"Placed (last load):    {perTypeCounts}");
            sb.AppendLine($"'Objects' layer:       {objR} SpriteRenderers / {objG} GameObjects");
            sb.AppendLine($"'Roofs' layer:         {roofR} SpriteRenderers / {roofG} GameObjects");
            sb.AppendLine($"Static-layer TOTAL:    {objR + roofR} SpriteRenderers / {objG + roofG} GameObjects" +
                          "   ← what RenderSprite would remove");
            sb.AppendLine($"'Mobiles' (stay GO):   {mobR} SpriteRenderers   (dynamic — critters/items, not a candidate)");
            sb.AppendLine($"'Tiles':               {tileR} SpriteRenderers   (meshed → expect ~0)");

            if (Totals.Count == 0)
                sb.AppendLine("Build cost:            (no builds measured yet)");
            foreach (KeyValuePair<string, Acc> kv in Totals)
            {
                Acc a = kv.Value;
                double avg = a.Builds > 0 ? a.Millis / a.Builds : 0;
                sb.AppendLine($"Build '{kv.Key}':        {a.Millis:F1} ms total, {a.Bytes / 1048576.0:F1} MB heap Δ, " +
                              $"{a.Builds} build(s) (avg {avg:F2} ms/sector)");
            }

            float fps = Time.smoothDeltaTime > 0f ? 1f / Time.smoothDeltaTime : 0f;
            sb.AppendLine($"Frame time:            {Time.smoothDeltaTime * 1000f:F1} ms ({fps:F0} fps)");

#if UNITY_EDITOR
            string render = EditorRenderStats();
            sb.AppendLine($"Render (editor):       {render ?? "unavailable"}");
#else
            sb.AppendLine("Render:                draw-call / batch counts are editor-only");
#endif
            return sb.ToString();
        }

#if UNITY_EDITOR
        // Read UnityEditor.UnityStats by reflection so this runtime assembly needs no UnityEditor reference;
        // the whole block is compiled out of player builds.
        private static Type _statsType;

        private static string EditorRenderStats()
        {
            _statsType ??= Type.GetType("UnityEditor.UnityStats, UnityEditor")
                        ?? Type.GetType("UnityEditor.UnityStats, UnityEditor.CoreModule");
            if (_statsType == null) return null;

            int Stat(string name)
            {
                System.Reflection.PropertyInfo pi = _statsType.GetProperty(name,
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                return pi != null && pi.GetValue(null) is int v ? v : -1;
            }

            return $"{Stat("drawCalls")} draw calls, {Stat("batches")} batches, " +
                   $"{Stat("setPassCalls")} set-pass, {Stat("triangles")} tris";
        }
#endif
    }
}
