using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // Reads the sectors ahead of the party and lays their things out where nobody sees them, a slice of each frame.
    public sealed partial class SectorLoader
    {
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

        private sealed class Prediction
        {
            internal string Path;
            internal ObjectLayer Layer;
            internal int Version;
            internal int TileIndex;
            internal Task<SectorReader.PreparedSector> Work;
        }

        private sealed class ObjectLayer
        {
            internal Transform Parent;
            internal IEnumerator Build;
            internal bool Ready;
        }

        private readonly Dictionary<Vector2Int, Prediction> _forecasts = new Dictionary<Vector2Int, Prediction>();
        private readonly Queue<Vector2Int> _forecastQueue = new Queue<Vector2Int>();
        private readonly Queue<Transform> _discardedLayers = new Queue<Transform>();
        private readonly List<Vector2Int> _obsoleteForecasts = new List<Vector2Int>(5);
        private Vector2Int? _forecastCenter;
        private Task _forecastWorker;
        private StreamBudget _streamBudget;

        internal int PendingForecasts => _forecasts.Count;

        internal int PendingDiscards => _discardedLayers.Count;

        public int StagedLayers { get; private set; }

        public int ForecastHits { get; private set; }

        private long SliceDeadline()
            => _streamBudget.Deadline(Time.frameCount, System.Diagnostics.Stopwatch.GetTimestamp());

        private int WarmTiles(SectorReader.PreparedSector data, int index)
        {
            using var sample = SectorMarkers.WarmTiles.Auto();
            return _tileMap.WarmTiles(data.Terrain, index, SliceDeadline());
        }

        internal static bool WithinWindow(Vector2Int sector, Vector2Int center, int radius)
            => Mathf.Abs(sector.x - center.x) <= radius && Mathf.Abs(sector.y - center.y) <= radius;

        // At most one speculative worker. It owns immutable inputs. A reversal or map
        // change discards the result without waiting for the worker or publishing a root.
        internal void Forecast(Vector2Int current, Vector2Int target)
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
                for (int dy = -_world.SectorRadius; dy <= _world.SectorRadius; dy++)
                    for (int dx = -_world.SectorRadius; dx <= _world.SectorRadius; dx++)
                    {
                        Vector2Int sector = next + new Vector2Int(dx, dy);
                        if (!Map.Sectors.ContainsKey(sector) && !_forecasts.ContainsKey(sector)) _forecastQueue.Enqueue(sector);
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
                if (_world.ShowsObjects) AdvanceForecastViews(next);
                return;
            }
            if (_forecastWorker?.IsCompleted == false) return;
            Vector2Int key = _forecastQueue.Dequeue();
            if (!Map.Sectors.ContainsKey(key)) StartForecast(key);
        }

        private void StartForecast(Vector2Int key)
        {
            if (!_files.TryFind(Map.Folder, FileOf(key.x, key.y), out string path) || path == null) return;
            var reader = _vfs.ResidentReader(path);
            if (reader == null) return;
            var forecast = new Prediction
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

        private void RetargetForecast(Vector2Int? next)
        {
            _obsoleteForecasts.Clear();
            foreach (var pair in _forecasts)
            {
                if (next.HasValue && WithinWindow(pair.Key, next.Value, _world.SectorRadius)
                    && pair.Value.Version == _vfs.MountVersion && !Map.Sectors.ContainsKey(pair.Key)) continue;
                DiscardLayer(pair.Value.Layer);
                _obsoleteForecasts.Add(pair.Key);
            }
            foreach (Vector2Int key in _obsoleteForecasts) _forecasts.Remove(key);
            _forecastQueue.Clear();
            _forecastCenter = next;
        }

        // Only stage invisible presentation and local authored values here. The last
        // MoveNext publishes the layer and is reserved for Load.
        private void AdvanceForecastViews(Vector2Int next)
        {
            int best = int.MaxValue;
            Prediction selected = null;
            Vector2Int sector = default;
            foreach (var pair in _forecasts)
            {
                Prediction candidate = pair.Value;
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
            selected.Layer ??= CreateLayer(selected.Work.Result, sector, _world.Root, true);
            AdvanceObjects(selected.Layer.Build);
        }

        private ObjectLayer CreateLayer(SectorReader.PreparedSector data, Vector2Int sector, Transform parent, bool paced)
        {
            long id = FileOf(sector.x, sector.y);
            var layer = new ObjectLayer { Parent = ObjectBuilder.NewChild("Objects", parent) };
            layer.Parent.gameObject.SetActive(false);
            layer.Build = RenderObjects(data.Objects, id, sector.x * SectorTiles, sector.y * SectorTiles, layer, paced);
            return layer;
        }

        private void DiscardLayer(ObjectLayer layer)
        {
            if (layer != null && layer.Parent) _discardedLayers.Enqueue(layer.Parent);
        }

        // Staged roots are inactive and have never registered with the simulation. Destroy
        // is deferred until end of frame, so visit each child at most once in this slice.
        private void DrainDiscardedLayer()
        {
            using var sample = SectorMarkers.Discard.Auto();
            Transform root = _discardedLayers.Peek();
            if (root)
            {
                long deadline = SliceDeadline();
                int remaining = root.childCount;
                for (int i = 0; i < 32 && remaining > 0; i++)
                {
                    Object.Destroy(root.GetChild(--remaining).gameObject);
                    if (System.Diagnostics.Stopwatch.GetTimestamp() >= deadline) break;
                }
                if (remaining > 0) return;
                Object.Destroy(root.gameObject);
            }
            _discardedLayers.Dequeue();
        }

        internal void ClearForecast()
        {
            RetargetForecast(null);
            while (_discardedLayers.Count > 0)
            {
                Transform root = _discardedLayers.Dequeue();
                if (root) Object.Destroy(root.gameObject);
            }
        }
    }
}
