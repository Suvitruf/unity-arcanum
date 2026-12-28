using System;
using System.Collections.Generic;
using System.Diagnostics;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Tile movement using the original engine's directed walk, then A* around obstacles.</summary>
    public static class Pathfinding
    {
        private const int StepCost = 10;
        private const int CombatWindowSize = 64;
        private const int CombatSegmentLength = 8;
        // Bound the optional proof independently of the caller's search budget.
        private const int ProofDelay = 48;
        private const int ProofRadius = 24;
        private const int ProofTileLimit = 256;
        private static readonly int[] BackoffDirections = { 4, 5, 3, 6, 2, 7, 1, 0 };

        private enum Goal { Exact, Adjacent, Closest }

        /// <summary>The original path.c one-second allowance shared by NPCs running a full local search.</summary>
        public sealed class NpcSearchBudget
        {
            private readonly Func<long> _milliseconds;
            private long _windowStart;
            private long _searchMilliseconds;
            private int _searches;

            /// <param name="milliseconds">A monotonic clock in milliseconds. Defaults to real time.</param>
            public NpcSearchBudget(Func<long> milliseconds = null)
            {
                _milliseconds = milliseconds ?? RealTimeMilliseconds;
            }

            private static long RealTimeMilliseconds() => (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));

            internal bool TryBegin(out long startedAt)
            {
                startedAt = _milliseconds();
                if (_searches == 0 || startedAt - _windowStart >= 1000)
                {
                    _windowStart = startedAt;
                    _searchMilliseconds = 0;
                    _searches = 0;
                }
                // path.c checks both limits before incrementing, with strict greater-than comparisons.
                if (_searches > 10 || _searchMilliseconds > 250) return false;
                _searches++;
                return true;
            }

            internal void Finish(long startedAt) => _searchMilliseconds += _milliseconds() - startedAt;
        }

        private readonly struct Grid
        {
            private readonly Func<int, int, bool> _walkable;
            private readonly ActorTraversal _actor;
            public ActorTraversal Movement => _actor;
            public bool HasActor => _actor != null;
            public RouteCosts CaptureCosts() => HasActor ? _actor.CaptureCosts() : default;

            public Grid(Func<int, int, bool> walkable) { _walkable = walkable; _actor = null; }
            public Grid(ActorTraversal actor) { _walkable = null; _actor = actor; }

            public bool CanStand(int x, int y) => HasActor ? _actor.CanStand(x, y) : _walkable(x, y);

            public bool TryStep(Vector2Int from, Vector2Int to, out int cost)
            {
                cost = 0;
                if (!HasActor) return CanStep(from, to, _walkable);
                if (!_actor.TryStep(from, to, out bool window)) return false;
                if (window) cost = 50;
                return true;
            }
        }

        private readonly struct Node
        {
            public readonly int Cost;
            public readonly int Direction;

            public Node(int cost, int direction)
            {
                Cost = cost;
                Direction = direction;
            }
        }

        private readonly struct Candidate
        {
            public readonly Vector2Int Tile;
            public readonly int Estimate;

            public Candidate(Vector2Int tile, int estimate)
            {
                Tile = tile;
                Estimate = estimate;
            }

            // path.c scans a row-major cost table and keeps the first tile with the lowest estimate.
            public bool Precedes(Candidate other)
            {
                if (Estimate != other.Estimate) return Estimate < other.Estimate;
                if (Tile.y != other.Tile.y) return Tile.y < other.Tile.y;
                return Tile.x < other.Tile.x;
            }
        }

        private sealed class SearchBuffers
        {
            public readonly Dictionary<Vector2Int, Node> Nodes = new Dictionary<Vector2Int, Node>();
            private readonly List<Candidate> _heap = new List<Candidate>();

            public int Count => _heap.Count;
            public int Expansions;
            public readonly HashSet<Vector2Int> Seen = new HashSet<Vector2Int>();
            public readonly List<Vector2Int> Reverse = new List<Vector2Int>();

            public void Push(Candidate item)
            {
                int index = _heap.Count;
                _heap.Add(item);
                while (index > 0)
                {
                    int parent = (index - 1) / 2;
                    if (!item.Precedes(_heap[parent])) break;
                    _heap[index] = _heap[parent];
                    index = parent;
                }
                _heap[index] = item;
            }

            public Candidate Pop()
            {
                Candidate first = _heap[0];
                int count = _heap.Count - 1;
                Candidate last = _heap[count];
                _heap.RemoveAt(count);
                if (count == 0) return first;
                int index = 0;
                while (index * 2 + 1 < count)
                {
                    int child = index * 2 + 1;
                    if (child + 1 < count && _heap[child + 1].Precedes(_heap[child])) child++;
                    if (!_heap[child].Precedes(last)) break;
                    _heap[index] = _heap[child];
                    index = child;
                }
                _heap[index] = last;
                return first;
            }

            public void Clear()
            {
                Nodes.Clear();
                _heap.Clear();
            }
        }

        // A nested query from the walkability callback can borrow its own buffers.
        [ThreadStatic] private static SearchBuffers _spareBuffers;

#if UNITY_EDITOR
        internal static event Action<Vector2Int, Vector2Int, Vector2Int, int> TowardSearch;
#endif

        public static List<Vector2Int> FindPath(Vector2Int start, Vector2Int goal,
            Func<int, int, bool> isWalkable, int maxExpansions = 8000)
            => Find(start, goal, new Grid(isWalkable), Goal.Exact, maxExpansions);

        /// <summary>Walk to any reachable neighbor of the goal, including on the near side of a blocked tile.</summary>
        public static List<Vector2Int> FindPathAdjacent(Vector2Int start, Vector2Int goal,
            Func<int, int, bool> isWalkable, int maxExpansions = 8000)
            => Find(start, goal, new Grid(isWalkable), Goal.Adjacent, maxExpansions);

        /// <summary>For scripted moves toward an unreachable or unloaded goal, return the closest route found.</summary>
        public static List<Vector2Int> FindPathToward(Vector2Int start, Vector2Int goal,
            Func<int, int, bool> isWalkable, int maxExpansions = 8000)
            => Find(start, goal, new Grid(isWalkable), Goal.Closest, maxExpansions);

        /// <summary>One local combat movement segment, as returned by path_make (path.c).</summary>
        public static List<Vector2Int> FindCombatPath(Vector2Int start, Vector2Int goal,
            Func<int, int, bool> isWalkable, bool adjacent = false, NpcSearchBudget budget = null)
            => Find(start, goal, new Grid(isWalkable), adjacent ? Goal.Adjacent : Goal.Exact, int.MaxValue, combat: true, budget: budget);

        /// <summary>Town map plotting only. anim_private.c sets a 200-step ceiling on each
        /// leg and anim.c limits detours relative to the direct distance.</summary>
        public static bool CanPlotTownLeg(Vector2Int start, Vector2Int goal, ActorTraversal movement)
        {
            const int MaxSteps = 200;
            int distance = Distance(start, goal);
            if (distance == 0 || distance > MaxSteps) return false;
            int steps = FindPath(start, goal, movement).Count;
            return steps > 0 && steps <= Mathf.Min(4 * distance + 5, MaxSteps);
        }

        public static List<Vector2Int> FindPath(Vector2Int start, Vector2Int goal, ActorTraversal movement, int maxExpansions = 8000)
            => Find(start, goal, new Grid(movement), Goal.Exact, maxExpansions);

        public static List<Vector2Int> FindPathAdjacent(Vector2Int start, Vector2Int goal, ActorTraversal movement, int maxExpansions = 8000)
            => Find(start, goal, new Grid(movement), Goal.Adjacent, maxExpansions);

        /// <summary>The walk up to an object that is to be used (<c>sub_427990</c>, anim.c:5943, retail 0x427990): the way
        /// leads onto its tile, so a wall right before it counts, and ends one step short. It is no longer than four
        /// steps for each tile of distance and five more. Only a door or a thing without a body may be approached
        /// from behind a wall.</summary>
        public static List<Vector2Int> FindPathToUse(Vector2Int start, WorldObject target, ActorTraversal movement)
        {
            Vector2Int goal = target.Tile;
            bool hasBody = target.Type == ObjectType.Container || target.Type == ObjectType.Scenery
                || target.Type == ObjectType.Pc || target.Type == ObjectType.Npc;
            List<Vector2Int> path;
            movement.Disregard(hasBody ? target : null);
            try { path = FindPath(start, goal, movement); }
            finally { movement.Disregard(null); }
            if (path.Count > 0 && path.Count <= 4 * Distance(start, goal) + 5)
            {
                path.RemoveAt(path.Count - 1);
                return path;
            }
            if (!hasBody) return FindPathAdjacent(start, goal, movement);
            path.Clear();
            return path;
        }

        private static readonly Unity.Profiling.ProfilerMarker TowardMarker = new Unity.Profiling.ProfilerMarker("Arcanum.Sector.Toward");

        public static List<Vector2Int> FindPathToward(Vector2Int start, Vector2Int goal, ActorTraversal movement, int maxExpansions = 8000)
        {
            using var sample = TowardMarker.Auto();
            return Find(start, goal, new Grid(movement), Goal.Closest, maxExpansions);
        }

        public static List<Vector2Int> FindCombatPath(Vector2Int start, Vector2Int goal, ActorTraversal movement,
            bool adjacent = false, NpcSearchBudget budget = null)
            => Find(start, goal, new Grid(movement), adjacent ? Goal.Adjacent : Goal.Exact, int.MaxValue, combat: true, budget: budget);

        /// <summary>The eight direct routes considered when a ranged attacker is too close (path.c 0x41F6C0).</summary>
        public static List<Vector2Int> FindBackoffPath(Vector2Int start, Vector2Int danger, int desiredDistance, ActorTraversal movement)
        {
            var path = new List<Vector2Int>();
            int steps = desiredDistance - Distance(start, danger);
            if (steps <= 0 || steps > CombatWindowSize / 2) return path;
            int facing = IsoProjection.LocationRot(danger.x - start.x, danger.y - start.y);
            // The AI passes only flag 0x0800. Known traps and windows interrupt the direct probe.
            RouteCosts costs = movement.CaptureCosts(useMovementFlags: false);
            foreach (int offset in BackoffDirections)
            {
                Vector2Int tile = start, direction = IsoProjection.DirDelta[(facing + offset) % 8];
                path.Clear();
                for (int i = 0; i < steps; i++)
                {
                    Vector2Int next = tile + direction;
                    if (!movement.TryStep(tile, next, out bool window) || window || costs.HazardCost(next) != 0) break;
                    path.Add(next);
                    tile = next;
                }
                if (path.Count == steps) return path;
            }
            path.Clear();
            return path;
        }

        private static List<Vector2Int> Find(Vector2Int start, Vector2Int goal, Grid grid,
            Goal kind, int maxExpansions, bool combat = false, NpcSearchBudget budget = null)
        {
            var path = new List<Vector2Int>();
            int distance = Distance(start, goal);
            if (maxExpansions <= 0 || (grid.HasActor && distance == 0) || AtGoal(distance, kind)) return path;
            if (combat && (distance == 0 || distance > CombatWindowSize / 2)) return path;
            if (kind == Goal.Exact && !grid.CanStand(goal.x, goal.y)) return path;

            RouteCosts costs = grid.CaptureCosts();
            int segmentLength = combat ? CombatSegmentLength : int.MaxValue;
            int directSteps = kind == Goal.Adjacent ? distance - 1 : distance;
            if (!costs.PreferDarkness && distance > 0 && directSteps < maxExpansions)
            {
                Vector2Int current = start;
                for (int i = 0; i < directSteps; i++)
                {
                    int rotation = IsoProjection.LocationRot(goal.x - current.x, goal.y - current.y);
                    Vector2Int next = current + IsoProjection.DirDelta[rotation];
                    if (!grid.TryStep(current, next, out int extra) || extra != 0 || costs.HazardCost(next) != 0) break;
                    if (path.Count < segmentLength) path.Add(next);
                    current = next;
                }
                if (AtGoal(Distance(current, goal), kind)) return path;
                path.Clear();
            }
            if (kind == Goal.Adjacent && !grid.HasActor)
            {
                bool hasNeighbor = false;
                foreach (Vector2Int offset in IsoProjection.DirDelta)
                {
                    if (!grid.CanStand(goal.x + offset.x, goal.y + offset.y)) continue;
                    hasNeighbor = true;
                    break;
                }
                if (!hasNeighbor) return path;
            }

            long startedAt = 0;
            if (budget != null && !budget.TryBegin(out startedAt)) return path;
            SearchBuffers buffers = _spareBuffers ?? new SearchBuffers();
            _spareBuffers = null;
            try
            {
                Search(start, goal, kind, grid, costs, maxExpansions, combat, segmentLength, buffers, path);
#if UNITY_EDITOR
                if (kind == Goal.Closest)
                    TowardSearch?.Invoke(start, goal, path.Count == 0 ? start : path[path.Count - 1], buffers.Expansions);
#endif
            }
            finally
            {
                buffers.Clear();
                _spareBuffers = buffers;
                budget?.Finish(startedAt);
            }
            return path;
        }

        private static void Search(Vector2Int start, Vector2Int goal, Goal kind, Grid grid, RouteCosts costs,
            int maxExpansions, bool combat, int segmentLength, SearchBuffers buffers, List<Vector2Int> path)
        {
            int distance = Distance(start, goal);
            bool omitLastStep = grid.HasActor && kind == Goal.Adjacent;
            int maxRotations = combat ? 4 * distance + 5 : int.MaxValue;
            Vector2Int delta = goal - start;
            var window = new RectInt(Mathf.Min(start.x, goal.x) - (CombatWindowSize - Mathf.Abs(delta.x)) / 2,
                Mathf.Min(start.y, goal.y) - (CombatWindowSize - Mathf.Abs(delta.y)) / 2, CombatWindowSize, CombatWindowSize);
            buffers.Nodes.Add(start, new Node(1, -1));
            buffers.Push(new Candidate(start, 1 + StepCost * distance));
            Vector2Int closest = start;
            float closestDistance = OctileDistance(start, goal);

            float checkedDistance = float.PositiveInfinity;
            buffers.Expansions = 0;
            while (buffers.Count > 0 && buffers.Expansions < maxExpansions)
            {
                Candidate candidate = buffers.Pop();
                Vector2Int current = candidate.Tile;
                Node node = buffers.Nodes[current];
                distance = Distance(current, goal);
                if (candidate.Estimate != node.Cost + StepCost * distance) continue; // superseded queue entry
                buffers.Expansions++;
                if (omitLastStep ? distance == 0 : AtGoal(distance, kind))
                {
                    Reconstruct(start, current, buffers.Nodes, segmentLength, path, omitLastStep, maxRotations);
                    return;
                }

                if (kind == Goal.Closest)
                {
                    float remaining = OctileDistance(current, goal);
                    if (remaining < closestDistance)
                    {
                        closestDistance = remaining;
                        closest = current;
                    }

                    // With non-negative surcharges the heuristic is consistent. A popped node's
                    // route is final, and ties keep the first endpoint. Do not cut short searches
                    // with darkness discounts, which can reopen a node.
                    if (grid.HasActor && !costs.PreferDarkness && buffers.Expansions >= ProofDelay
                        && closestDistance < checkedDistance)
                    {
                        checkedDistance = closestDistance;
                        if (NoCloserLanding(grid.Movement, goal, closestDistance, buffers)) break;
                    }
                }

                for (int rotation = 0; rotation < IsoProjection.DirDelta.Length; rotation++)
                {
                    Vector2Int next = current + IsoProjection.DirDelta[rotation];
                    if (combat && !window.Contains(next)) continue;
                    int cost = node.Cost + StepCost;
                    if (node.Direction >= 0 && node.Direction != rotation) cost++;
                    // Entering a darker tile may save six points. Preserve cheaper alternate approaches.
                    int minimum = costs.PreferDarkness ? cost - 6 : cost;
                    if (buffers.Nodes.TryGetValue(next, out Node existing) && existing.Cost <= minimum) continue;
                    int remaining = StepCost * Distance(next, goal);
                    if ((minimum + remaining) / StepCost > maxRotations) continue;
                    if (!(omitLastStep && next == goal))
                    {
                        if (!grid.TryStep(current, next, out int extra)) continue;
                        cost += extra;
                    }
                    cost += costs.HazardCost(next) + costs.LightCost(current, next);
                    if (existing.Cost > 0 && existing.Cost <= cost) continue;
                    int estimate = cost + remaining;
                    if (estimate / StepCost > maxRotations) continue;
                    buffers.Nodes[next] = new Node(cost, rotation);
                    buffers.Push(new Candidate(next, estimate));
                }
            }
            if (kind == Goal.Closest) Reconstruct(start, closest, buffers.Nodes, segmentLength, path);
        }

        // A short walk to an inaccessible goal can otherwise exhaust the entire scripted search.
        // Work backwards from every strictly better landing. If none can be approached, further A*
        // expansions cannot change the result. Any uncertainty falls back to the original search.
        private static bool NoCloserLanding(ActorTraversal movement, Vector2Int goal, float best, SearchBuffers buffers)
        {
            int radius = Mathf.CeilToInt(best) - 1;
            if (radius > ProofRadius) return false;
            List<Vector2Int> queue = buffers.Reverse;
            HashSet<Vector2Int> seen = buffers.Seen;
            queue.Clear();
            seen.Clear();
            for (int y = -radius; y <= radius; y++)
            {
                for (int x = -radius; x <= radius; x++)
                {
                    Vector2Int tile = goal + new Vector2Int(x, y);
                    if (OctileDistance(tile, goal) >= best || !movement.TerrainAllows(tile)) continue;
                    if (buffers.Nodes.ContainsKey(tile) || queue.Count >= ProofTileLimit) return false;
                    seen.Add(tile);
                    queue.Add(tile);
                }
            }

            // Test incoming edges, including both diagonal decompositions. Even a walker starting
            // outside the loaded ring is in Nodes, so check that before rejecting its terrain.
            for (int i = 0; i < queue.Count; i++)
            {
                Vector2Int to = queue[i];
                foreach (Vector2Int offset in IsoProjection.DirDelta)
                {
                    Vector2Int from = to + offset;
                    if (seen.Contains(from) || !movement.MayApproach(from, to)) continue;
                    if (buffers.Nodes.ContainsKey(from) || queue.Count >= ProofTileLimit) return false;
                    if (!movement.TerrainAllows(from)) continue;
                    seen.Add(from);
                    queue.Add(from);
                }
            }
            return true;
        }

        /// <summary>A single tile step is legal when the destination and both flanks of a diagonal are clear.</summary>
        public static bool CanStep(Vector2Int from, Vector2Int to, Func<int, int, bool> isWalkable)
        {
            if (Distance(from, to) != 1 || !isWalkable(to.x, to.y)) return false;
            if (from.x == to.x || from.y == to.y) return true;
            return isWalkable(from.x, to.y) && isWalkable(to.x, from.y);
        }

        private static int Distance(Vector2Int a, Vector2Int b)
            => Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));

        private static bool AtGoal(int distance, Goal kind) => distance == (kind == Goal.Adjacent ? 1 : 0);

        // Keep the scripted best-effort endpoint metric for goals outside the loaded grid.
        private static float OctileDistance(Vector2Int a, Vector2Int b)
        {
            int dx = Mathf.Abs(a.x - b.x), dy = Mathf.Abs(a.y - b.y);
            return Mathf.Max(dx, dy) + 0.41421356f * Mathf.Min(dx, dy);
        }

        private static void Reconstruct(Vector2Int start, Vector2Int current, Dictionary<Vector2Int, Node> nodes,
            int segmentLength, List<Vector2Int> path, bool omitLastStep = false, int maxRotations = int.MaxValue)
        {
            while (current != start)
            {
                path.Add(current);
                current -= IsoProjection.DirDelta[nodes[current].Direction];
            }
            if (path.Count > maxRotations) { path.Clear(); return; }
            if (omitLastStep && path.Count > 0) path.RemoveAt(0);
            path.Reverse();
            if (path.Count > segmentLength) path.RemoveRange(segmentLength, path.Count - segmentLength);
        }
    }
}
