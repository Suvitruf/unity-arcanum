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
                || Interaction.IsAsleep(actor) || Combat.TurnBasedActive || _controllers.FighterOf(actor) || IsNpcPickupPending(actor)) return false;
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
            if (_map.State == null || AiKos.IsMonstrous(actor)) return false;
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
            int radius = Mathf.Clamp(actor.EnsureCritter().Stats.Effective(Stat.Perception) - 5, 1, 10);
            Vector2Int here = actor.Tile;
            for (int y = here.y - radius; y <= here.y + radius; y++)
            {
                for (int x = here.x - radius; x <= here.x + radius; x++)
                {
                    List<WorldObject> objects = _map.State.ObjectsAt(new Vector2Int(x, y));
                    if (objects == null) continue;
                    foreach (WorldObject candidate in objects)
                    {
                        if (!candidate || candidate.Off || (candidate.ObjectFlags & 0x1001) != 0) continue;
                        if (type.HasValue ? candidate.Type == type.Value : Interaction.IsItemType(candidate.Type))
                        {
                            int distance = CombatGeometry.TileDistance(here, candidate.Tile);
                            // Retail 0x4A9064 skips equal and greater distances; ties keep the first object.
                            if (distance < nearest && IsAvailablePickup(candidate) && CanTake(actor, candidate))
                            {
                                ground = candidate;
                                nearest = distance;
                            }
                        }
                        else if (!firstPile && candidate.Type == ObjectType.Container && candidate.PrototypeNumber == WorldObject.JunkPilePrototype)
                        {
                            if (candidate.Inventory == null) continue;
                            foreach (WorldObject entry in candidate.Inventory)
                            {
                                if (!entry || (type.HasValue && entry.Type != type.Value)) continue;
                                if (IsAvailablePickup(entry) && CanTake(actor, entry))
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

        private bool CanTake(WorldObject actor, WorldObject item) => _itemRules.CheckInsert(item, actor, out _) == ItemRefusal.None;

        private static bool IsAvailablePickup(WorldObject item)
            => item && !item.Off && (item.ObjectFlags & 1u) == 0 && (item.ItemFlags & 0x80010) == 0 && item.Worth != 0;

        // anim.c:14329 queues the item. A pile can form or collapse during the walk, but
        // anim.c:7866 only allows taking that same item from the ground or a live junk pile.
        internal WorldObject PickupDestination(WorldObject item)
        {
            if (!item || item.Off || (item.ObjectFlags & 1u) != 0) return null;
            if (string.IsNullOrEmpty(item.ParentOid)) return (item.ObjectFlags & 0x1000u) == 0 ? item : null;
            WorldObject pile = _map.State.ByOid(item.ParentOid);
            return pile && !pile.Off && (pile.ObjectFlags & 1u) == 0 && pile.PrototypeNumber == WorldObject.JunkPilePrototype
                && pile.Inventory != null && pile.Inventory.Contains(item) ? pile : null;
        }

        private bool CompleteNpcPickup(WorldObject actor, WorldObject item)
        {
            WorldObject destination = PickupDestination(item);
            if (!destination || destination.Tile != actor.Tile || !Combat.TrySpend(actor.Critter, 1)) return false;
            if (!_packs.Transfer(item, actor)) return false; // what no longer fits is refused there, and the creature says why
            // Ammunition joins the stack the creature holds inside the insert itself (item.c:3715).
            if (!actor || actor.IsDead) return true;
            RecordCombatAction(actor, "pickup", destination, actor.Tile);
            return true;
        }
    }
}
