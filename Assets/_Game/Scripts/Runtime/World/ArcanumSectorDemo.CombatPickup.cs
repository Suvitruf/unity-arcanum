using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private const int LookForAmmo = 0x08000000, LookForWeapon = 0x02000000, LookForArmor = 0x04000000;
        internal const int JunkPilePrototype = 3023 + BasicPrototypeOffset;
        private readonly HashSet<WorldObject> _npcPickupGoals = new HashSet<WorldObject>();

        internal bool IsNpcPickupPending(WorldObject actor) => _npcPickupGoals.Count != 0 && _npcPickupGoals.Contains(actor);
        internal void EndNpcPickup(WorldObject actor) => _npcPickupGoals.Remove(actor);

        // ai_action_perform_non_combat (0x4AC5C7). The one-in-a-hundred roll
        // applies to unrequested items only. Blindness gates the typed search.
        internal bool TryIdlePickup(WorldObject actor, int roll)
        {
            if (!actor || actor.Type != ObjectType.Npc || actor.IsDead || actor.Off || actor == _dialogWith
                || (actor.ObjectFlags & 0x101u) != 0 || (actor.NpcFlags & WorldObject.OnfAiWaitHere) != 0
                || (actor.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) != 0
                || IsAsleep(actor) || Combat.TurnBasedActive || actor.ActiveCombatant || IsNpcPickupPending(actor)) return false;
            if (roll != 1 && (actor.NpcFlags & (LookForAmmo | LookForWeapon | LookForArmor)) == 0) return false;
            if (!CombatStats.CanAct(actor.EnsureCritter())) return false;
            if (TryStartNpcPickup(actor)) return true;
            if (roll != 1 || (_windows && _windows.TryGetOpenWindow(out UI.InventoryWindow _))) return false;
            return StartPickup(actor, null);
        }

        // ai_look_for_item consumes each requested category as it is tried. A successful goal leaves later categories pending.
        internal bool TryStartNpcPickup(WorldObject actor)
        {
            if (!actor || (actor.NpcFlags & (LookForAmmo | LookForWeapon | LookForArmor)) == 0
                || (actor.CritterFlags & 0x1080) != 0 || IsNpcPickupPending(actor)) return false;
            if (_windows && _windows.TryGetOpenWindow(out UI.InventoryWindow _)) return false;
            return TryPickupCategory(actor, LookForAmmo, ObjectType.Ammo)
                || TryPickupCategory(actor, LookForWeapon, ObjectType.Weapon)
                || TryPickupCategory(actor, LookForArmor, ObjectType.Armor);
        }

        private bool TryPickupCategory(WorldObject actor, int flag, ObjectType type)
        {
            if ((actor.NpcFlags & flag) == 0) return false;
            actor.NpcFlags &= ~flag;
            return StartPickup(actor, type);
        }

        private bool StartPickup(WorldObject actor, ObjectType? type)
        {
            if (_worldState == null || AiKos.IsMonstrous(actor)) return false;
            WorldObject item = FindNpcPickup(actor, type, out WorldObject destination);
            if (!item) return false;
            if (!actor.TryGetComponent(out ScriptedSkillController goal)) goal = actor.gameObject.AddComponent<ScriptedSkillController>();
            if (goal.Busy) return false;
            _npcPickupGoals.Add(actor);
            goal.Begin(this, actor, destination, PixelsPerUnit, () => CompleteNpcPickup(actor, item), false, item);
            return true;
        }

        private WorldObject FindNpcPickup(WorldObject actor, ObjectType? type, out WorldObject destination)
        {
            WorldObject ground = null, firstPile = null, pileItem = null;
            int nearest = int.MaxValue;
            PickupSpace space = null;
            int radius = Mathf.Clamp(actor.EnsureCritter().Stats.Effective(Stat.Perception) - 5, 1, 10);
            Vector2Int here = actor.Tile;
            for (int y = here.y - radius; y <= here.y + radius; y++)
            {
                for (int x = here.x - radius; x <= here.x + radius; x++)
                {
                    List<WorldObject> objects = _worldState.ObjectsAt(new Vector2Int(x, y));
                    if (objects == null) continue;
                    foreach (WorldObject candidate in objects)
                    {
                        if (!candidate || candidate.Off || (candidate.ObjectFlags & 0x1001) != 0) continue;
                        if (type.HasValue ? candidate.Type == type.Value : IsItem(candidate.Type))
                        {
                            int distance = CombatGeometry.TileDistance(here, candidate.Tile);
                            // Retail 0x4A9064 skips equal and greater distances; ties keep the first object.
                            if (distance < nearest && IsAvailablePickup(candidate) && (space ??= new PickupSpace(this, actor)).FindSlot(candidate) >= 0)
                            {
                                ground = candidate;
                                nearest = distance;
                            }
                        }
                        else if (!firstPile && candidate.Type == ObjectType.Container && candidate.PrototypeNumber == JunkPilePrototype)
                        {
                            if (candidate.Inventory == null) continue;
                            foreach (WorldObject entry in candidate.Inventory)
                            {
                                if (!entry || (type.HasValue && entry.Type != type.Value)) continue;
                                if (IsAvailablePickup(entry) && (space ??= new PickupSpace(this, actor)).FindSlot(entry) >= 0)
                                {
                                    firstPile = candidate;
                                    pileItem = entry;
                                }
                                break;
                            }
                        }
                    }
                }
            }
            destination = ground ? ground : firstPile;
            return ground ? ground : pileItem;
        }

        private static bool IsAvailablePickup(WorldObject item)
            => item && !item.Off && (item.ObjectFlags & 1u) == 0 && (item.ItemFlags & 0x80010) == 0 && item.Worth != 0;

        // anim.c:14329 queues the item. A pile can form or collapse during the walk, but
        // anim.c:7866 only allows taking that same item from the ground or a live junk pile.
        internal WorldObject PickupDestination(WorldObject item)
        {
            if (!item || item.Off || (item.ObjectFlags & 1u) != 0) return null;
            if (string.IsNullOrEmpty(item.ParentOid)) return (item.ObjectFlags & 0x1000u) == 0 ? item : null;
            WorldObject pile = _worldState.ByOid(item.ParentOid);
            return pile && !pile.Off && (pile.ObjectFlags & 1u) == 0 && pile.PrototypeNumber == JunkPilePrototype
                && pile.Inventory != null && pile.Inventory.Contains(item) ? pile : null;
        }

        private bool CompleteNpcPickup(WorldObject actor, WorldObject item)
        {
            WorldObject destination = PickupDestination(item);
            if (!destination || destination.Tile != actor.Tile || !Combat.TrySpend(actor.Critter, 1)) return false;
            int location = new PickupSpace(this, actor).FindSlot(item);
            if (location < 0 || !TryTransferItem(item, actor, location)) return false;
            // Ammunition joins the stack the creature holds inside the insert itself (item.c:3715).
            if (!actor || actor.IsDead) return true;
            RecordCombatAction(actor, "pickup", destination, actor.Tile);
            return true;
        }

        // item_check_insert uses the inventory art's footprint, a 10 by 12 critter pack and carrying capacity.
        private sealed class PickupSpace
        {
            private const int Columns = 10, Rows = 12;
            private readonly int[] _occupied = new int[Rows];
            private readonly ArcanumSectorDemo _world;
            private readonly WorldObject _actor;
            private readonly int _weightAvailable;

            internal PickupSpace(ArcanumSectorDemo world, WorldObject actor, WorldObject removed = null, WorldObject displaced = null)
            {
                _world = world;
                _actor = actor;
                Critter critter = actor.EnsureCritter();
                int weight = 0;
                if (actor.Inventory != null)
                {
                    foreach (WorldObject held in actor.Inventory)
                    {
                        if (!held || held == removed || held == displaced) continue;
                        weight += CritterMovement.ItemWeight(held, critter);
                        if (held.InvLocation >= 0 && held.InvLocation < Columns * Rows)
                            Occupy(held.InvLocation, Size(held));
                    }
                    // Older saves can leave loose inventory entries without an assigned grid cell.
                    foreach (WorldObject held in actor.Inventory)
                    {
                        if (!held || held == removed || held == displaced || held.InvLocation >= 0) continue;
                        Vector2Int size = Size(held);
                        int location = FirstFit(size);
                        if (location >= 0) Occupy(location, size);
                    }
                }
                _weightAvailable = DerivedStats.CarryWeight(critter.Stats) - weight;
            }

            internal int FindSlot(WorldObject item)
            {
                if (CritterMovement.ItemWeight(item, _actor.Critter) > _weightAvailable) return -1;
                if (item.Type == ObjectType.Ammo && _actor.Inventory != null
                    && _actor.Inventory.Exists(held => held && held.Type == ObjectType.Ammo && held.PrototypeNumber == item.PrototypeNumber)) return 0;
                return FirstFit(Size(item));
            }

            private Vector2Int Size(WorldObject item)
            {
                if (!item.Icon && _world._vfs != null) _world.EnsureInventoryIcon(item);
                if (!item.Icon) return Vector2Int.one;
                Rect rect = item.Icon.rect;
                return new Vector2Int(Mathf.Max(1, Mathf.CeilToInt(rect.width / 32)), Mathf.Max(1, Mathf.CeilToInt(rect.height / 32)));
            }

            private int FirstFit(Vector2Int size)
            {
                for (int y = 0; y + size.y <= Rows; y++)
                {
                    for (int x = 0; x + size.x <= Columns; x++)
                    {
                        int mask = ((1 << size.x) - 1) << x;
                        int dy = 0;
                        while (dy < size.y && (_occupied[y + dy] & mask) == 0) dy++;
                        if (dy == size.y) return y * Columns + x;
                    }
                }
                return -1;
            }

            private void Occupy(int location, Vector2Int size)
            {
                int x = location % Columns, y = location / Columns;
                int mask = ((1 << Mathf.Min(size.x, Columns - x)) - 1) << x;
                for (int row = y; row < Mathf.Min(Rows, y + size.y); row++) _occupied[row] |= mask;
            }
        }
    }
}
