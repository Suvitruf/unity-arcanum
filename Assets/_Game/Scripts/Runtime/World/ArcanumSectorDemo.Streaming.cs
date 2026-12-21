using System.Collections.Generic;
using System.Threading.Tasks;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private static readonly Unity.Profiling.ProfilerMarker PublishMarker = new Unity.Profiling.ProfilerMarker("Arcanum.Sector.Publish");

        private static readonly Unity.Profiling.ProfilerMarker WarmTilesMarker = new Unity.Profiling.ProfilerMarker("Arcanum.Sector.WarmTiles");

        private int WarmTiles(SectorReader.PreparedSector data, int index)
        {
            using var sample = WarmTilesMarker.Auto();
            return _tileMap.WarmTiles(data.Terrain, index, SliceDeadline());
        }

        private static readonly Unity.Profiling.ProfilerMarker TerrainStepMarker = new Unity.Profiling.ProfilerMarker("Arcanum.Sector.TerrainStep");

        internal struct StreamBudget
        {
            private int _frame;
            private long _deadline;

            internal long Deadline(int frame, long now)
            {
                if (_deadline == 0 || frame != _frame)
                {
                    _frame = frame;
                    _deadline = now + System.Diagnostics.Stopwatch.Frequency / 500;
                }
                return _deadline;
            }
        }

        private StreamBudget _streamBudget;

        private long SliceDeadline()
            => _streamBudget.Deadline(Time.frameCount, System.Diagnostics.Stopwatch.GetTimestamp());

        private sealed class Forecast
        {
            internal string Path;
            internal ObjectLayer Layer;
            internal int Version;
            internal int TileIndex;
            internal Task<SectorReader.PreparedSector> Work;
        }

        private readonly Dictionary<Vector2Int, Forecast> _forecasts = new Dictionary<Vector2Int, Forecast>();
        private readonly Queue<Vector2Int> _forecastQueue = new Queue<Vector2Int>();
        private Vector2Int? _forecastCenter;
        private Task _forecastWorker;
        private sealed class ObjectLayer
        {
            internal Transform Parent;
            internal System.Collections.IEnumerator Build;
            internal bool Ready;
        }

        public int StagedLayers { get; private set; }
        public int ForecastHits { get; private set; }
        public bool IsSectorStreaming { get; private set; }

        private ObjectLayer CreateLayer(SectorReader.PreparedSector data, Vector2Int sector, Transform parent, bool paced)
        {
            long id = (long)(_centerCx + sector.x) | ((long)(_centerCy + sector.y) << 26);
            var layer = new ObjectLayer { Parent = NewChild("Objects", parent) };
            layer.Parent.gameObject.SetActive(false);
            layer.Build = RenderObjects(data.Objects, id, sector.x * SectorTiles, sector.y * SectorTiles, layer, paced);
            return layer;
        }

        // Only stage invisible presentation and local authored values here. The last
        // MoveNext publishes the layer and is reserved for LoadSectorAsync.
        private void AdvanceForecastViews(Vector2Int next)
        {
            int best = int.MaxValue;
            Forecast selected = null;
            Vector2Int sector = default;
            foreach (var pair in _forecasts)
            {
                Forecast candidate = pair.Value;
                if (!candidate.Work.IsCompleted || candidate.Work.Result == null || candidate.Layer?.Ready == true) continue;
                int distance = (pair.Key - next).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                selected = candidate;
                sector = pair.Key;
            }

            if (selected == null) return;
            if (selected.TileIndex < SectorTerrain.TileCount)
            {
                selected.TileIndex = WarmTiles(selected.Work.Result, selected.TileIndex);
                return;
            }
            selected.Layer ??= CreateLayer(selected.Work.Result, sector, transform, true);
            AdvanceObjects(selected.Layer.Build);
        }

        private static readonly Unity.Profiling.ProfilerMarker DiscardMarker = new Unity.Profiling.ProfilerMarker("Arcanum.Sector.Discard");
        private readonly Queue<Transform> _discardedLayers = new Queue<Transform>();
        private readonly List<Vector2Int> _obsoleteForecasts = new List<Vector2Int>(5);

        internal static bool WithinWindow(Vector2Int sector, Vector2Int center, int radius)
            => Mathf.Abs(sector.x - center.x) <= radius && Mathf.Abs(sector.y - center.y) <= radius;

        private void DiscardLayer(ObjectLayer layer)
        {
            if (layer != null && layer.Parent) _discardedLayers.Enqueue(layer.Parent);
        }

        // Staged roots are inactive and have never registered with the simulation. Destroy
        // is deferred until end of frame, so visit each child at most once in this slice.
        private void DrainDiscardedLayer()
        {
            using var sample = DiscardMarker.Auto();
            Transform root = _discardedLayers.Peek();
            if (root)
            {
                long deadline = SliceDeadline();
                int remaining = root.childCount;
                for (int i = 0; i < 32 && remaining > 0; i++)
                {
                    Destroy(root.GetChild(--remaining).gameObject);
                    if (System.Diagnostics.Stopwatch.GetTimestamp() >= deadline) break;
                }
                if (remaining > 0) return;
                Destroy(root.gameObject);
            }
            _discardedLayers.Dequeue();
        }

        private void RetargetForecast(Vector2Int? next)
        {
            _obsoleteForecasts.Clear();
            foreach (var pair in _forecasts)
            {
                if (next.HasValue && WithinWindow(pair.Key, next.Value, SectorRadius)
                    && pair.Value.Version == _vfs.MountVersion && !_sectors.ContainsKey(pair.Key)) continue;
                DiscardLayer(pair.Value.Layer);
                _obsoleteForecasts.Add(pair.Key);
            }
            foreach (Vector2Int key in _obsoleteForecasts) _forecasts.Remove(key);
            _forecastQueue.Clear();
            _forecastCenter = next;
        }

        private void ClearForecast()
        {
            RetargetForecast(null);
            while (_discardedLayers.Count > 0)
            {
                Transform root = _discardedLayers.Dequeue();
                if (root) Destroy(root.gameObject);
            }
        }

        // At most one speculative worker. It owns immutable inputs. A reversal or map
        // change discards the result without waiting for the worker or publishing a root.
        private void ForecastSectors(Vector2Int current, Vector2Int target)
        {
            if (_forecastWorker?.IsCompleted == true) _forecastWorker = null;
            Vector2Int next = WorldState.SectorOf(target.x, target.y);
            if (current == next || _vfs.ResidentFileCount == 0)
            {
                if (_forecastCenter.HasValue) RetargetForecast(null);
                if (_discardedLayers.Count > 0) DrainDiscardedLayer();
                return;
            }

            if (_forecastCenter != next)
            {
                RetargetForecast(next);
                for (int dy = -SectorRadius; dy <= SectorRadius; dy++)
                    for (int dx = -SectorRadius; dx <= SectorRadius; dx++)
                    {
                        Vector2Int sector = next + new Vector2Int(dx, dy);
                        if (!_sectors.ContainsKey(sector) && !_forecasts.ContainsKey(sector)) _forecastQueue.Enqueue(sector);
                    }
            }

            // Bound discarded memory by the existing forecast window.
            if (_discardedLayers.Count > 0)
            {
                DrainDiscardedLayer();
                return;
            }
            if (_forecastQueue.Count == 0 || _forecasts.Count >= 5)
            {
                if (ShowObjects) AdvanceForecastViews(next);
                return;
            }
            if (_forecastWorker?.IsCompleted == false) return;
            Vector2Int key = _forecastQueue.Dequeue();
            if (!_sectors.ContainsKey(key)) StartForecast(key);
        }

        private void StartForecast(Vector2Int key)
        {
            long nid = (long)(_centerCx + key.x) | ((long)(_centerCy + key.y) << 26);
            if (!TrySectorSource(_mapFolder, nid, out string path) || path == null) return;
            var reader = _vfs.ResidentReader(path);
            if (reader == null) return;
            var forecast = new Forecast
            {
                Path = path,
                Version = _vfs.MountVersion,
                Work = Task.Run(() =>
                {
                    // A failed prediction is retried and diagnosed by the normal loader.
                    try { return PrepareSector(reader()); }
                    catch (System.Exception) { return null; }
                })
            };
            _forecastWorker = forecast.Work;
            _forecasts.Add(key, forecast);
        }
    }
}
