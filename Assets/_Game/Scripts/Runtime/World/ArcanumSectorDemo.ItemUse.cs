using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.Text;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Using an item (engine <c>item_use_on_obj</c>, item.c:1415, retail 0x462CC0; <c>item_use_on_loc</c>,
    /// 0x462FC0; <c>item_ui_activate</c> / <c>item_ui_apply</c>, item_ui.c, 0x571AA0 / 0x571CB0).
    /// <para>One dispatcher, in the engine's order: a scroll asks for wits; an item that needs a target
    /// and has none is aimed; a trap device is set or laid — before the item's script and without
    /// action points; the item's own use script may do it all; an item with a mana store casts; and only
    /// then the plain uses — four action points, then reading, the lockpick, the healing kit, food that
    /// does nothing.</para>
    /// <para>It is reached from the inventory's use box (no target, or the player with Shift), from its
    /// secondary button (always the player itself), from the click that ends the item mode, and from the
    /// hotkey bar.</para>
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        private const int OifIsMagical = 0x4;           // OIF_IS_MAGICAL — on no shipped prototype
        private const int OifCanUseBox = 0x80;          // OIF_CAN_USE_BOX
        private const int OifNeedsTarget = 0x100;       // OIF_NEEDS_TARGET
        private const int OifNoRangedUse = 0x100000;    // OIF_NO_RANGED_USE: walked up to before it is used
        private const int ItemUseActionPoints = 4;      // item.c:1451, :1470
        private const int ScrollTooDumbLine = 113;      // item.mes: "The scroll requires an Intelligence of 5 or more to use."
        private const int NoEffectLine = 201;           // item.mes: "You feel no effect."
        private const int CannotTrapLine = 2, AlreadyTrappedLine = 3; // trap.mes
        private const int TargetNotDamagedLine = 606;   // spell.mes: "The target is already fully healed."
        private const int ScrollIntelligence = 5;       // spell_min_intelligence (magictech.c:1472)
        private const uint ItemUsedTrigger = 0x1000;    // MT_ITEM_TRIG_ITEM_USED
        private const ulong TgtObjDamaged = 0x100000;   // TGT_OBJ_DAMAGED

        private WorldObject _aimedItem;
        private MesFile _spellMes;

        /// <summary>An item waits for its target (the interface's item mode).</summary>
        public bool IsTargetingItem
        {
            get
            {
                // The interface has one mode: a spell or a throw aimed since has taken this one's place.
                if (_aimedItem && (IsTargetingSpell || IsTargetingThrow)) _aimedItem = null;
                return _aimedItem;
            }
        }

        /// <summary><c>sub_462C30</c> (item.c:1404): the item is one that is used through the use box, the
        /// secondary button or a hotkey slot.</summary>
        public static bool IsUsable(WorldObject item) => item && (item.ItemFlags & OifCanUseBox) != 0;

        public static bool IsLockpick(WorldObject item)
            => item && item.Type == ObjectType.Generic && (item.GenericFlags & OgfIsLockpick) != 0;

        /// <summary><c>trap_is_trap_device</c> (trap.c:536).</summary>
        public static bool IsTrapDevice(WorldObject item)
            => item && item.Type == ObjectType.Generic && (item.GenericFlags & OgfIsTrapDevice) != 0;

        // item.c:1456: the "magic" branch of the dispatcher — in the shipped data, a mana store alone.
        private static bool IsCharged(WorldObject item) => item.SpellMana != 0 || (item.ItemFlags & OifIsMagical) != 0;

        public WorldObject SpellWeapon
        {
            get
            {
                WorldObject item = _playerObject ? WornItem(_playerObject, EquipmentSlots.Weapon) : null;
                return item && IsCharged(item) && item.ItemComplexity > 0 ? item : null;
            }
        }

        public Spell ItemSpellAt(WorldObject item, int slot)
        {
            if (!item || !_playerObject || item.ParentOid != _playerObject.Oid || (item.ObjectFlags & 1u) != 0
                || slot < 0 || slot >= 5 || item.ItemComplexity <= 0 || !IsIdentified(item)) return null;
            int id = item.ItemSpellAt(slot);
            return id >= 0 && id < 80 ? FindSpell(id) : null;
        }

        private Spell ItemSpellById(WorldObject item, int id)
        {
            for (int i = 0; i < 5; i++)
            {
                Spell spell = ItemSpellAt(item, i);
                if (spell != null && spell.Id == id && spell.ItemTriggers == 0) return spell;
            }
            return null;
        }

        public void ActivateItemSpell(WorldObject item, int id, bool shift)
        {
            Spell spell = ItemSpellById(item, id);
            if (spell != null && IsCharged(item)) CastSpell(spell, shift, item);
        }

        private Spell FirstSpellOf(WorldObject item) => item.ItemSpell >= 0 ? FindSpell(item.ItemSpell) : null;

        /// <summary>The player uses an item of its own with no target named (the use box, a hotkey slot),
        /// or on itself (<paramref name="onSelf"/>: the secondary button; Shift). Nothing outside the
        /// player's turn in a turn-based fight (inven_ui.c:1660, :2053).</summary>
        public void UseOwnItem(WorldObject item, bool onSelf)
        {
            Critter pc = LocalCritter;
            if (!item || pc == null || !_playerObject || item.ParentOid != _playerObject.Oid) return;
            if (Combat.TurnBasedActive && !Combat.IsTurn(pc)) return;
            UseItemOnObject(_playerObject, item, onSelf ? _playerObject : null);
        }

        /// <summary><c>item_use_on_obj(source, item, target)</c> (item.c:1415, retail 0x462CC0).</summary>
        public void UseItemOnObject(WorldObject actor, WorldObject item, WorldObject target)
        {
            Critter user = actor ? actor.EnsureCritter() : null;
            if (user == null || !item) return;
            bool isPlayer = actor == _playerObject;

            if (item.Type == ObjectType.Scroll && user.Stats.Effective(Stat.Intelligence) < ScrollIntelligence)
            {
                if (isPlayer) ShowHudWarning(MesLine(ref _itemMes, "mes/item.mes", ScrollTooDumbLine));
                return;
            }

            if (!target && (item.ItemFlags & OifNeedsTarget) != 0)
            {
                if (isPlayer) BeginItemTargeting(item);
                return;
            }

            // A trap device is dealt with before the use script and before the four action points:
            // setting a trap and laying a charge cost neither (item.c:1445).
            if (IsTrapDevice(item))
            {
                if (TimedExplosiveSpell(item) >= 0) UseChargeOn(actor, item, target);
                else SetTrapOn(actor, item, target);
                return;
            }

            // The item's own use script: one that says "skip the default" has done it all.
            if (!RunAttachedScript(actor, item, Sap.Use, target))
            {
                Combat.TrySpend(user, ItemUseActionPoints);
                return;
            }

            if (!actor || !item || (item.ObjectFlags & 1u) != 0) return;
            if (IsCharged(item))
            {
                CastFromItem(user, item, target, null); // the cast takes its own action points
                return;
            }

            Combat.TrySpend(user, ItemUseActionPoints);
            switch (item.Type)
            {
                case ObjectType.Written:
                    if (isPlayer) ReadWrittenItem(item);
                    break;
                case ObjectType.Generic:
                    // Nothing happens, and nothing is said, for a lockpick on what has no lock; a kit is
                    // used on whatever it was pointed at (item.c:1481).
                    if (IsLockpick(item))
                    {
                        if (IsLockable(target)) StartItemSkill(actor, item, target, SkillPickLocks);
                    }
                    else if ((item.GenericFlags & OgfIsHealingItem) != 0 && target) StartItemSkill(actor, item, target, SkillHeal);

                    break;
                case ObjectType.Food:
                    // Food that carries no spell: retail destroys it for anybody, and tells a player.
                    if (actor.Type == ObjectType.Pc) ShowHudWarning(MesLine(ref _itemMes, "mes/item.mes", NoEffectLine)); // item.c:1506
                    NotifyObjectConsumed(item);
                    break;
                case ObjectType.Scroll:
                    NotifyObjectConsumed(item);
                    break;
            }
        }

        /// <summary><c>item_use_on_loc(source, item, loc)</c> (item.c:1525, retail 0x462FC0): no use script
        /// on this road, and no test of a scroll user's wits.</summary>
        public void UseItemOnTile(WorldObject actor, WorldObject item, Vector2Int tile)
        {
            Critter user = actor ? actor.EnsureCritter() : null;
            if (user == null || !item) return;
            if (IsTrapDevice(item))
            {
                if (TimedExplosiveSpell(item) >= 0) LayChargeAt(actor, item, tile);
                else SetTrapAt(actor, item, tile);
                return;
            }

            if (IsCharged(item))
            {
                CastFromItem(user, item, null, tile);
                return;
            }

            Combat.TrySpend(user, ItemUseActionPoints);
            if (item.Type == ObjectType.Written)
            {
                if (actor == _playerObject) ReadWrittenItem(item);
                return;
            }

            if (item.Type == ObjectType.Food || item.Type == ObjectType.Scroll) NotifyObjectConsumed(item);
        }

        // sub_4605E0 → sub_57CE30 (tb_ui.c:331), then mt_item_notify_used (mt_item.c:516): a first spell
        // that waits for no trigger is cast with the item as its source — on its holder for a spell that
        // takes none else —, the spells that answer "the item was used" go off on what it was used on,
        // and food and scrolls are gone after one use.
        private void CastFromItem(Critter user, WorldObject item, WorldObject target, Vector2Int? tile)
        {
            Spell first = FirstSpellOf(item);
            if (first != null && first.ItemTriggers == 0 && user is PlayerCharacter)
            {
                if (!CanActivateSpell(user, first, item)) return;
                if (ImmediateSpell(first, false)) target = user.Body;
                if (!target && !tile.HasValue)
                {
                    AimSpell(first, item);
                    return;
                }

                DispatchSpell(user, first, target, target ? null : tile, item, consumeItem: false, admitted: FinishUse);
                return;
            }
            FinishUse();

            void FinishUse()
            {
                if (item && user.Body && !NotifyItemUsed(user, item, target)) return;
                if (item && (item.ObjectFlags & 1u) == 0) ConsumeItemCastCharge(item);
            }
        }

        // handle_item_event_func with MT_ITEM_TRIG_ITEM_USED (mt_item.c:187): each of the item's spells,
        // up to the first empty slot, that carries the trigger — and passes its chance — is cast as a
        // friendly spell on what the spell list names; "Item_Used" names the thing the item was used on.
        private bool NotifyItemUsed(Critter actor, WorldObject item, WorldObject usedOn)
        {
            WorldObject self = actor.Body;
            for (int slot = 0; item && slot < 5; slot++)
            {
                int id = item.ItemSpellAt(slot);
                if (id < 0) break;
                Spell triggered = FindSpell(id & 0xFF);
                if (triggered == null || (triggered.ItemTriggers & ItemUsedTrigger) == 0 || !RollItemTrigger(triggered.ItemTriggers)) continue;
                WorldObject target = ItemEventTarget(triggered.ItemTriggers, self, usedOn);
                if (!target) continue;
                CastOutcome result = DispatchSpell(actor, triggered, target, sourceItem: item, consumeItem: false, itemTrigger: ItemUsedTrigger);
                if (!result.Ok && result.Result != CastResult.Resisted) return false;
            }
            return true;
        }

        private const uint PickupTrigger = 0x80000000, DropTrigger = 0x01000000;
        private const uint WearTrigger = 0x20000000, UnwearTrigger = 0x40000000;
        private const uint ParentHit = 0x02000000, MeleeHit = 0x100;
        private const uint ParentDamages = 0x10000, WithItem = 0x20000, TargetHit = 0x40000;

        private static WorldObject ItemEventTarget(uint flags, WorldObject holder, WorldObject extra)
        {
            if ((flags & 0x2000) != 0) return extra;
            if ((flags & 0x4000) != 0) return WornItem(extra, EquipmentSlots.Weapon);
            if ((flags & 0x8000) != 0) return WornItem(extra, EquipmentSlots.Armor);
            return (flags & (MeleeHit | 0x800000)) != 0 ? null : holder;
        }

        private void NotifySpellWear(WorldObject holder, WorldObject item, bool wearing)
        {
            if (holder == _playerObject) RemoveItemSpellHotkeys(item);
            RunWornEvent(holder, item, null, wearing ? WearTrigger : UnwearTrigger);
        }

        private void NotifySpellPossession(WorldObject holder, WorldObject item, bool acquired)
        {
            if (!acquired && holder == _playerObject) RemoveItemSpellHotkeys(item);
            RunWornEvent(holder, item, null, acquired ? PickupTrigger : DropTrigger);
        }

        private void NotifyWornItems(WorldObject holder, WorldObject extra, uint trigger)
        {
            if (!holder || (holder.Type != ObjectType.Pc && holder.Type != ObjectType.Npc)) return;
            // mt_item_notify_parent_attacks_obj sets store_attacker_obj once. The first
            // occupied slot consumes it even when its spells do not match the event.
            WorldObject attacker = trigger == CombatScriptCallbacks.ParentAttacking ? holder : null;
            for (int slot = 0; holder && slot <= EquipmentSlots.Boots; slot++)
            {
                WorldObject item = WornItem(holder, slot);
                if (!item) continue;
                RunWornEvent(holder, item, extra, trigger, attacker);
                attacker = null;
            }
        }

        // mt_item_notify_parent_hit and mt_item_notify_parent_dmgs_obj visit slots in inventory order.
        private void NotifySpellHit(WorldObject attacker, WorldObject defender, Weapon weapon)
        {
            uint flags = ParentHit;
            if (weapon != null && !weapon.IsRanged) flags |= MeleeHit;
            NotifyWornItems(defender, attacker, flags);
            for (int slot = 0; slot <= EquipmentSlots.Boots; slot++)
            {
                WorldObject item = WornItem(attacker, slot);
                if (!item) continue;
                RunWornEvent(attacker, item, defender, ParentDamages);
                RunWornEvent(attacker, item, defender, TargetHit);
                if (weapon != null && item == weapon.SourceItem) RunWornEvent(attacker, item, defender, WithItem);
            }
        }

        private void RunWornEvent(WorldObject holder, WorldObject item, WorldObject extra, uint trigger, WorldObject attacker = null)
        {
            if (!item || !holder || item.ItemSpell < 0) return;
            for (int slot = 0; slot < 5 && item && holder; slot++)
            {
                int id = item.ItemSpellAt(slot);
                if (id < 0 || id == 10000) break;
                Spell spell = FindSpell(id & 0xFF);
                if (spell == null || (spell.ItemTriggers & trigger) == 0) continue;
                WorldObject target;
                if (trigger == UnwearTrigger || trigger == DropTrigger)
                {
                    // sub_4573D0 matches the first parent, target and spell, even after inventory removal.
                    target = holder;
                    if (Casting.Maintenance != null)
                        foreach (MaintainedSpell active in Casting.Maintenance.Active)
                            if (active.Parent == holder && active.TargetObject == holder && active.Spell.Id == spell.Id)
                            {
                                Casting.Maintenance.End(active);
                                break;
                            }
                }
                else
                {
                    if (!RollItemTrigger(spell.ItemTriggers)) continue;
                    target = ItemEventTarget(spell.ItemTriggers, holder, extra);
                }
                if (!target || !holder || !item) continue;
                Casting.CastObject(holder.EnsureCritter(), spell, target, sourceItem: item, itemTrigger: trigger,
                    origin: new SpellOrigin(holder, item, attacker));
            }
        }

        // anim_goal_use_item_on_obj_with_skill (anim.c:14189): the walk up to the target, then the skill
        // with the item — which must still be the actor's. On oneself there is no walk.
        private void StartItemSkill(WorldObject actor, WorldObject item, WorldObject target, int skill)
        {
            if (actor == target)
            {
                RunItemSkill(actor, item, target, skill, 0, hadTool: true);
                return;
            }

            if (actor == _playerObject && _playerCtrl)
            {
                // The player's own walk, so that a click elsewhere still calls it off.
                _playerCtrl.ApproachThen(target, () => RunItemSkill(actor, item, target, skill, 0, hadTool: true));
                return;
            }

            ActionUseItem(actor, item, target, skill, 0);
        }

        // ---- the item mode ----

        /// <summary><c>item_ui_activate</c> (item_ui.c:72, retail 0x571AA0): nothing for an owner that is
        /// off, dead or unconscious. An item whose spell takes no target but its user is used at once;
        /// any other is aimed — if the four action points of its use are there. Returns whether the
        /// item is now aimed (the inventory closes then).</summary>
        public bool BeginItemTargeting(WorldObject item)
        {
            Critter pc = LocalCritter;
            if (!item || pc == null || !_playerObject || item.ParentOid != _playerObject.Oid) return false;
            if (_playerObject.Off || CombatStats.IsDead(pc) || CombatStats.IsUnconscious(pc)) return false;
            if (IsCharged(item) && FirstSpellOf(item) is Spell first && first.Target == SpellTarget.Self)
            {
                // item_ui.c:103: a mask of "self" is applied where the owner stands, at once.
                CancelItemTargeting();
                UseItemOnObject(_playerObject, item, _playerObject);
                return false;
            }

            if (!Combat.CanSpend(pc, ItemUseActionPoints)) return false;
            CancelSpellTargeting(); // the interface has one mode at a time
            CancelSkillTargeting();
            CancelFollowerOrder();
            if (_windows != null && _windows.TryGetOpenWindow(out UI.InventoryWindow inventory)) _windows.CloseWindow(inventory);
            _aimedItem = item;
            return true;
        }

        /// <summary>The secondary button, or anything that takes the interface elsewhere
        /// (<c>item_ui_deactivate</c>).</summary>
        public void CancelItemTargeting() => _aimedItem = null;

        /// <summary>The item being aimed is a technological one: the pointer is TechCur and not the
        /// spell pointer (item_ui.c:117, <c>OBJ_F_ITEM_MAGIC_TECH_COMPLEXITY</c> below zero).</summary>
        public bool IsAimedItemTechnological => IsTargetingItem && _aimedItem.ItemComplexity < 0;

        internal bool CanAimItemAt(WorldObject target)
        {
            if (!_aimedItem || !target) return false;
            Spell spell = IsCharged(_aimedItem) ? FirstSpellOf(_aimedItem) : null;
            return spell == null || MatchesSpellObject(spell.StageTargets[0], target, _playerObject, _aimedItem);
        }

        /// <summary>Whether the aimed item takes a tile as its target (<c>sub_5719F0</c>, 0x5719F0): a
        /// trap device does, and an item whose spell is cast at a place.</summary>
        public bool AimedItemTakesTiles
        {
            get
            {
                if (!IsTargetingItem) return false;
                if (IsTrapDevice(_aimedItem)) return true;
                return IsCharged(_aimedItem) && FirstSpellOf(_aimedItem) is Spell spell && spell.Target == SpellTarget.Location;
            }
        }

        /// <summary>The primary button on an object while an item is aimed (<c>item_ui_apply</c>, retail
        /// 0x571CB0). The mode always ends. For a lockpick, with the Follower Skills option and without the
        /// left Ctrl, the best of the party does it: scored with the PC's first lockpick, but working —
        /// and walking — with its own. An item that may be used from afar is used where the player
        /// stands — a charged one within its spell's reach; anything else is walked up to first.</summary>
        public void ApplyItemAt(WorldObject target, bool leftControlHeld)
        {
            bool eligible = CanAimItemAt(target);
            WorldObject item = _aimedItem;
            _aimedItem = null;
            Critter pc = LocalCritter;
            if (!item || !target || pc == null || CombatStats.IsDead(pc) || CombatStats.IsUnconscious(pc)) return;

            WorldObject actor = _playerObject;
            if (IsLockpick(item) && Gameplay.FollowerSkills && !leftControlHeld)
            {
                WorldObject firstPick = FirstGenericItem(_playerObject, OgfIsLockpick);
                Critter best = PickSkillUser(pc, target, firstPick, SkillPickLocks);
                if (best != pc && best.Body)
                {
                    actor = best.Body;
                    item = FirstGenericItem(actor, OgfIsLockpick);
                    if (!item)
                    {
                        // No lockpick of its own: the goal is given directly, with no item — and so with no
                        // item script, no action points and no test of the target (0x571E5C).
                        ActionUseItem(actor, null, target, SkillPickLocks, 0);
                        return;
                    }
                }
            }

            // The target must be one the item's spell takes: a healer's salve is refused for the hale
            // with the line of the spell interface (intgame.c:3020, spell_ui.c:101).
            Spell spell = IsCharged(item) ? FirstSpellOf(item) : null;
            if (spell != null && actor == _playerObject && ((spell.StageTargets[0]?.Flags ?? 0UL) & TgtObjDamaged) != 0
                && target.EnsureCritter() is Critter aimedAt && aimedAt.Stats.HpDamage <= 0)
            {
                ShowHudMessage(UI.UiMessageKind.Feedback, MesLine(ref _spellMes, "mes/spell.mes", TargetNotDamagedLine)); // spell_ui.c:109
                return;
            }

            if (!eligible || item.ParentOid != actor.Oid) return;
            bool charged = IsCharged(item);
            bool inReach = !charged || spell == null || TileDistance(LiveTile(actor), LiveTile(target)) <= spell.Range;
            bool direct = (item.ItemFlags & OifNoRangedUse) == 0 && inReach;
            if (direct || actor != _playerObject || !_playerCtrl || actor == target)
            {
                UseItemOnObject(actor, item, target);
                return;
            }

            // AG_USE_ITEM_ON_OBJECT: walk up, then the same use — if the item is still the user's.
            _playerCtrl.ApproachThen(target, () =>
            {
                if (item && actor && target && item.ParentOid == actor.Oid) UseItemOnObject(actor, item, target);
            });
        }

        /// <summary>The primary button on the ground while an item that takes tiles is aimed
        /// (item_ui.c:198): a charged item is used on the place from where the player stands; a trap
        /// device is carried to within a tile of it first (<c>AG_USE_ITEM_ON_TILE</c>).</summary>
        public void ApplyItemAtTile(Vector2Int tile)
        {
            WorldObject item = _aimedItem;
            _aimedItem = null;
            Critter pc = LocalCritter;
            if (!item || pc == null || CombatStats.IsDead(pc) || CombatStats.IsUnconscious(pc)) return;
            if (IsCharged(item) && !IsTrapDevice(item))
            {
                if (item.ParentOid == _playerObject.Oid && MatchesSpellTile(FirstSpellOf(item)?.StageTargets[0], tile, _playerObject))
                    UseItemOnTile(_playerObject, item, tile);
                return;
            }

            if (!IsTrapDevice(item) || !_playerCtrl) return;
            _playerCtrl.ApproachTileThen(tile, () =>
            {
                if (item && _playerObject && item.ParentOid == _playerObject.Oid) UseItemOnTile(_playerObject, item, tile);
            });
        }

        // ---- traps that are set (the spike trap, the bear trap) ----

        /// <summary><c>trap_use_on_obj</c> (trap.c:314, retail 0x4BC2E0) for a device with no second
        /// spell: on a wall, its tile; else only a door or a container whose own use slot is empty takes
        /// it — the device's whole script slot moves there, the device is gone, and the thing is the
        /// party's trap, known to it. No skill, no roll, no action points.</summary>
        private void SetTrapOn(WorldObject user, WorldObject item, WorldObject target)
        {
            if (!user || !item || !target) return;
            if (target.Type == ObjectType.Wall)
            {
                SetTrapAt(user, item, LiveTileOf(target));
                return;
            }

            if ((target.Type != ObjectType.Portal && target.Type != ObjectType.Container) || target.UseScriptNum != 0)
            {
                if (user == _playerObject) ShowHudWarning(MesLine(ref _trapMessages, "mes/trap.mes", CannotTrapLine));
                return;
            }

            CopyUseScript(item, target);
            NotifyObjectConsumed(item);
            WriteSpellObjectFlags(target, "obj_f_flags", target.ObjectFlags | PlayerTrapFlag | SpottedTrapFlag);
            ShowTrapMarker(target); // trap_mark_known(…, PLACED): the spotted eye candy, and no message
        }

        /// <summary><c>trap_use_at_loc</c> (trap.c:366, retail 0x4BC480): refused where a trap lies
        /// already; else the trap object of the device's script (30000…30007 → basic prototypes
        /// 26000…26007) is made there with the device's script slot, drawn and known to the party.
        /// Nothing else is asked of the tile.</summary>
        private void SetTrapAt(WorldObject user, WorldObject item, Vector2Int tile)
        {
            if (!user || !item || _worldState == null) return;
            System.Collections.Generic.List<WorldObject> there = _worldState.ObjectsAt(tile);
            for (int i = 0; there != null && i < there.Count; i++)
            {
                if (!there[i] || there[i].Off || there[i].Type != ObjectType.Trap) continue;
                if (user == _playerObject) ShowHudWarning(MesLine(ref _trapMessages, "mes/trap.mes", AlreadyTrappedLine));
                return;
            }

            int script = item.UseScriptNum;
            int basic = script >= MagicTrap && script <= TrapSource ? 26000 + script - MagicTrap
                : ((GetScript(script)?.Flags ?? 0) & 2) != 0 ? 26000 : 26001;
            WorldObject trap = SpawnSpellObject(basic + BasicPrototypeOffset, tile);
            if (!trap) return;
            CopyUseScript(item, trap);
            trap.ObjectFlags = (trap.ObjectFlags | PlayerTrapFlag | SpottedTrapFlag) & ~OfDontDraw;
            if (trap.View) trap.View.enabled = true;
            _permanentSpellObjects.Add(trap);
            NotifyObjectConsumed(item);
        }

        // The whole slot — number, counters, flags — as trap.c copies it: the counters are the trap's
        // damage and the spell it casts on its victim.
        private static void CopyUseScript(WorldObject from, WorldObject to)
        {
            WorldObject.ScriptSlotState source = from.ScriptSlot((int)Sap.Use), slot = to.ScriptSlot((int)Sap.Use);
            SetScriptSlot(to, Sap.Use, from.UseScriptNum);
            slot.Counters = source.Counters;
            slot.Flags = source.Flags;
        }

        /// <summary><c>object_is_lockable</c> (object.c:4011): a door or a container that is not a junk pile.</summary>
        public static bool IsLockable(WorldObject target)
            => target && (target.Type == ObjectType.Portal
                || (target.Type == ObjectType.Container && target.PrototypeNumber != JunkPilePrototype));
    }
}
