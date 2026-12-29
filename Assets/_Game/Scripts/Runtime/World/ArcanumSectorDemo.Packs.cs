using System.Collections.Generic;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What packs and trade are given by the world.</summary>
    public sealed partial class ArcanumSectorDemo : IItemWorld, IPackWorld, ITradeWorld, IInventoryWorld
    {
        void IItemWorld.CaptureItemLocation(WorldObject item, WorldObject holder) => CaptureItemLocation(item, holder);
        void IPackWorld.CaptureItemLocation(WorldObject item, WorldObject holder) => CaptureItemLocation(item, holder);

        Vector2Int IPackWorld.LiveTileOf(WorldObject obj) => LiveTileOf(obj);
        WorldObject IPackWorld.FindObject(string oid) => FindSpellObject(oid);
        bool IPackWorld.IsDestroyed(WorldObject item) => _worldItems.IsRemoved(item.Oid);
        WorldObject IPackWorld.CreateItem(int prototype, string use) => CreateItemFromProto(prototype, -1, $"{use}_{System.Guid.NewGuid():N}");
        void IPackWorld.LayOnPile(WorldObject item, Vector2Int tile) => ScatterBrokenContainerItem(item, tile);
        void IPackWorld.ScheduleItemDecay(WorldObject item) => ScheduleSpilledItemDecay(item);
        void IPackWorld.NotifyWear(WorldObject holder, WorldObject item, bool isWorn) => NotifySpellWear(holder, item, isWorn);
        void IPackWorld.NotifyPossession(WorldObject holder, WorldObject item, bool isHeld) => NotifySpellPossession(holder, item, isHeld);
        void IPackWorld.NotifyContents(WorldObject holder) => InvalidateMagicChoices(holder);
        void IPackWorld.RefreshEquipment(WorldObject holder) => RefreshEquipment(holder);
        void IPackWorld.ReweighLoad(WorldObject holder, int levelBefore, bool isQuiet) => ReweighLoad(holder, levelBefore, isQuiet);
        void IPackWorld.FloatOver(WorldObject over, string text, Color color) => FloatOver(over, text, color);

        /// <summary>Takes a thing out of the world for good. False when its script keeps it.</summary>
        public bool TryDestroy(WorldObject item)
        {
            NotifyObjectConsumed(item);
            return !item || (item.ObjectFlags & 1u) != 0;
        }

        SkillActionResult ITradeWorld.Gamble(Critter player, WorldObject npc, WorldObject item)
            => SkillActions.Invoke(player, npc, item, (int)BasicSkill.Gambling, 0, CreateSkillEnvironment(), _skillRandom);

        void ITradeWorld.Repair(Critter npc, WorldObject item)
            => SkillActions.Invoke(npc, item, null, SkillRepair, 0, CreateSkillEnvironment(), _skillRandom, forced: true);

        void ITradeWorld.RefreshItem(WorldObject item) => RefreshSkillItem(item);

        Critter IInventoryWorld.AdjacentFollower(Critter subject, bool isNext) => AdjacentFollower(subject, isNext);

        /// <summary>The pointer rests on a thing of the inventory window (<c>sub_57CD60</c>, tb_ui.c:270): its
        /// <c>SAP_EXAMINE</c> script runs for the player. Unlike the world pointer's examine (<see cref="ExamineUnderPointer"/>),
        /// the returned <c>run_default</c> does not suppress the item's description — inven_ui.c always shows it after.</summary>
        public void ExamineItem(WorldObject item)
        {
            if (item && _playerObject) RunExamineScript(item, _playerObject);
        }

        private void RefreshEquipment(WorldObject holder)
        {
            if (!holder) return;
            if (holder == _playerObject && _playerCtrl) _playerCtrl.Body.Wear(holder);
            holder.GetComponent<FollowerController>()?.RefreshEquipment();
            if (NpcCombatant.TryGet(holder, out NpcCombatant brain)) brain.RefreshEquipment();
        }

        bool IDialogHost.TryTransferItem(WorldObject item, WorldObject from, WorldObject to) => _packs.Transfer(item, to);

        IEnumerable<WorldObject> IDialogHost.DialogItemHolders(NpcCharacter npc, bool pcSide)
        {
            if (pcSide)
            {
                yield return _playerObject;
                foreach (WorldObject follower in DirectFollowersOf(_playerObject)) yield return follower;
                yield break;
            }

            WorldObject body = npc?.Body;
            yield return body;
            // critter_substitute_inventory_get: none for an NPC that has a leader.
            WorldObject store = body ? SubstituteInventoryOf(body) : null;
            if (store) yield return store;
        }

        // The `in` effect when item_transfer fails (dialog.c:2098-2130). Given to the player, the thing is put down at the
        // player's feet; given to an NPC, at the NPC's feet when a PC leads it, else it is destroyed. Either way it has left the
        // giver.
        void IDialogHost.DialogItemNotTaken(WorldObject item, WorldObject receiver)
        {
            if (!item || !receiver) return;
            if (receiver == _playerObject || FollowerRules.PcLeader(receiver, FindNpcLeader)) _packs.LayDown(item, LiveTileOf(receiver));
            else NotifyObjectConsumed(item);
        }
    }
}
