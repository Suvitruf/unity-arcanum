using System.Collections.Generic;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Who moves and fights for a creature at the moment. The world keeps this list. The creature itself knows nothing of
    /// them: they know the whole world, and one creature remembered somewhere would keep all of it in memory.
    /// </summary>
    internal sealed class ActorControllers
    {
        private sealed class Entry
        {
            public FollowerController Follower;
            public NpcCombatant Fighter;
            public ScriptedMoveController Walker;
            public ActorTraversal Blocking, Ignoring;
        }

        private readonly Dictionary<WorldObject, Entry> _entries = new Dictionary<WorldObject, Entry>();
        private readonly List<WorldObject> _gone = new List<WorldObject>();
        private readonly HashSet<NpcCombatant> _fighters = new HashSet<NpcCombatant>();
        private readonly List<FollowerController> _followers = new List<FollowerController>();

        /// <summary>Everybody whose brain is on.</summary>
        public HashSet<NpcCombatant> Fighters => _fighters;

        /// <summary>Everybody who follows now, in the order they began.</summary>
        public List<FollowerController> Followers => _followers;

        /// <summary>It follows somebody, or did.</summary>
        public FollowerController FollowerOf(WorldObject actor) => Find(actor)?.Follower;

        /// <summary>Null while its brain is off.</summary>
        public NpcCombatant FighterOf(WorldObject actor) => Find(actor)?.Fighter;

        /// <summary>A script or a schedule has made it walk.</summary>
        public ScriptedMoveController WalkerOf(WorldObject actor) => Find(actor)?.Walker;

        public void AddFollower(WorldObject actor, FollowerController follower)
        {
            Get(actor).Follower = follower;
            if (!_followers.Contains(follower)) _followers.Add(follower);
        }

        /// <summary>Follows nobody now. It is still known as the one to ask.</summary>
        public void RemoveFollower(FollowerController follower) => _followers.Remove(follower);

        public void SetWalker(WorldObject actor, ScriptedMoveController walker) => Get(actor).Walker = walker;

        public void AddFighter(WorldObject actor, NpcCombatant fighter)
        {
            Get(actor).Fighter = fighter;
            _fighters.Add(fighter);
        }

        /// <summary>A brain that is switched off may have been replaced already.</summary>
        public void RemoveFighter(WorldObject actor, NpcCombatant fighter)
        {
            _fighters.Remove(fighter);
            Entry entry = Find(actor);
            if (entry != null && ReferenceEquals(entry.Fighter, fighter)) entry.Fighter = null;
        }

        /// <summary>How it moves among walls, doors and others. Kept, since asked for with every step.</summary>
        public ActorTraversal TraversalOf(ITraversalWorld world, WorldObject actor, bool ignoreCritters)
        {
            if (!actor) return new ActorTraversal(world, actor, ignoreCritters);
            Entry entry = Get(actor);
            return ignoreCritters
                ? entry.Ignoring ??= new ActorTraversal(world, actor, true)
                : entry.Blocking ??= new ActorTraversal(world, actor, false);
        }

        /// <summary>Forgets the creatures that are no more.</summary>
        public void Prune()
        {
            foreach (WorldObject actor in _entries.Keys)
                if (!actor) _gone.Add(actor);
            foreach (WorldObject actor in _gone) _entries.Remove(actor);
            _gone.Clear();
        }

        private Entry Find(WorldObject actor) => !ReferenceEquals(actor, null) && _entries.TryGetValue(actor, out Entry entry) ? entry : null;

        private Entry Get(WorldObject actor)
        {
            if (!_entries.TryGetValue(actor, out Entry entry)) _entries.Add(actor, entry = new Entry());
            return entry;
        }
    }
}
