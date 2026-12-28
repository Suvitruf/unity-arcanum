using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>The world as <see cref="SectorLoader"/> sees it: which map, how much of it, and who takes in what a sector
    /// brings. What the save says of a thing, its scripts and its timers are the world's business.</summary>
    internal interface ISectorWorld
    {
        LoadedMap Map { get; }

        /// <summary>The sectors stand under it.</summary>
        Transform Root { get; }

        Vector2Int PlayerTile { get; }

        /// <summary>The party goes to another place of the maps, or has begun to.</summary>
        bool IsChangingMap { get; }

        /// <summary>The way has begun, and the screen is dark until the party stands there.</summary>
        bool IsBetweenMaps { get; }

        // ---- the options of the scene ----
        int SectorRadius { get; }
        bool JoinsGround { get; }
        bool ShowsObjects { get; }
        bool ShowsRoofs { get; }
        bool HidesMissiles { get; }
        bool LogsPortals { get; }
        bool LogsHeartbeats { get; }

        // ---- the things of the map ----
        /// <summary>Changes that the save holds for a map which has not been entered yet are laid over its records.</summary>
        void PatchSavedChanges();

        /// <summary>Mends a record that the game's data has in the wrong place.</summary>
        void Correct(string path, byte[] bytes, ObjectInstance record);

        void Patch(ObjectInstance record);

        /// <summary>Every mobile thing is known, and in which sector it stands: events that wait for one learn where.</summary>
        void PlaceEvents(Dictionary<string, Vector2Int> sectorOf);

        // ---- the parts of a sector, in the order in which they come ----
        void RegisterScripts(SectorReader.PreparedSector data, long sectorId, Vector2Int sector);

        /// <summary>A thing stands in its place: the save is laid over it and the world knows it from now on. One that is
        /// no longer there is destroyed.</summary>
        void Publish(WorldObject body, ObjectInstance record);

        /// <summary>A shut door blocks the opening it stands in.</summary>
        void CloseDoorway(Vector2Int tile, SectorHandle sector);

        /// <summary>The thing of a record that lies in a pack is not in the world yet, nor anywhere else by now.</summary>
        bool MayBePacked(ObjectInstance record);

        /// <summary>The same for a thing in a pack as <see cref="Publish"/>. False when it is destroyed.</summary>
        bool PublishPacked(WorldObject item);

        /// <summary>The packs of a sector are filled. Whoever has just joined the party gets what the save holds.</summary>
        void RestoreFollowers();

        /// <summary>All of a sector stands: what the save has there besides comes back, and it can be walked on.</summary>
        void Complete(SectorHandle sector, long sectorId);

        // ---- what breaks off ----
        /// <summary>Forgets a thing, without writing anything down.</summary>
        void Withdraw(WorldObject body);

        /// <summary>The same for a whole sector.</summary>
        void Drop(SectorHandle sector);
    }
}
