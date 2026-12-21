using System.Collections.Generic;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// The travelling party: a set of <see cref="Critter"/> members — the local player, AI followers
    /// (recruited NPCs), and, when multiplayer lands, remote players. It models only *membership*; how each
    /// member is controlled (local input, AI follow, or network) lives on the member itself (see
    /// <see cref="PlayerCharacter.OwnerPeerId"/>/<see cref="PlayerCharacter.IsLocal"/>), so the party stays
    /// simple and straightforward to network-sync. Follow behaviour for AI members is driven separately by a
    /// FollowerController; this just tracks who's in the group.
    /// </summary>
    public sealed class Party
    {
        private readonly List<Critter> _members = new List<Critter>();

        public IReadOnlyList<Critter> Members => _members;
        public int Count => _members.Count;

        public event System.Action<Critter> MemberJoined;
        public event System.Action<Critter> MemberLeft;

        public bool Contains(Critter c) => c != null && _members.Contains(c);

        public void Add(Critter c)
        {
            if (c == null || _members.Contains(c)) return;
            _members.Add(c);
            MemberJoined?.Invoke(c);
        }

        public void Remove(Critter c)
        {
            if (c != null && _members.Remove(c)) MemberLeft?.Invoke(c);
        }
    }
}
