using System.Collections.Generic;

namespace Arcanum.Magick
{
    /// <summary>Arcanum's 16 magick colleges (engine spell college order). Each has 5 spell levels.</summary>
    public enum MagickCollege
    {
        Conveyance, Divination, Air, Earth, Fire, Water, Force, Mental, Meta, Morph,
        Nature, NecromanticBlack, NecromanticWhite, Phantasm, Summoning, Temporal
    }

    /// <summary>Self (the caster), Other (a single object/critter), or Location (a ground tile — the engine's
    /// <c>TGT_TILE</c> family, e.g. Wall of Fire — clicked on terrain, not a creature).</summary>
    public enum SpellTarget { Self, Other, Location }

    /// <summary>Target sub-type / self filters from the <c>[Begin] AoE:</c> flags (the engine's TGT_* bits,
    /// applied per candidate in <c>target_context_evaluate</c>, target.c:463) — an area cast rejects victims
    /// that fail these. Only the filters our critters can answer are modelled; the rest stay permissive.</summary>
    [System.Flags]
    public enum TargetFilter
    {
        None = 0,
        NoSelf = 1 << 0,            // Tgt_Obj_No_Self — rejects the caster (self AND source, target.c:523)
        RequireAnimal = 1 << 1,     // Tgt_Obj_ST_Critter_Animal (OCF_ANIMAL)
        ExcludeAnimal = 1 << 2,     // Tgt_Obj_No_ST_Critter_Animal
        RequireUndead = 1 << 3,     // Tgt_Obj_ST_Critter_Undead (OCF_UNDEAD)
        ExcludeUndead = 1 << 4,     // Tgt_Obj_No_ST_Critter_Undead
        ExcludeMechanical = 1 << 5, // Tgt_Obj_No_ST_Critter_Mechanical (OCF_MECHANICAL)
        RequireDead = 1 << 6,       // Tgt_Obj_ST_Critter_Dead (critter_is_dead)
        ExcludeDead = 1 << 7,       // Tgt_Obj_No_ST_Critter_Dead
        RequireGood = 1 << 8,       // Tgt_Obj_ST_Critter_Good (STAT_ALIGNMENT ≥ 0)
        ExcludePc = 1 << 9,         // Tgt_Obj_No_T_PC
    }

    /// <summary>The eye-candy overlay layer — from the SpellEyeCandy.mes <c>Flags:</c> tokens (animfx.c):
    /// <c>overlay_f</c> (in front of the target), <c>overlay_b</c> (behind), <c>overlay_fb</c> (both layers,
    /// separate <c>_F</c>/<c>_B</c> art files), <c>underlay</c> (flat under the object).</summary>
    public enum SpellFxLayer { Foreground, Background, ForegroundAndBackground, Underlay }

    /// <summary>The engine's 6 per-spell eye-candy slots (<c>MagicTechEyeCandyType</c>, magictech.h). Each spell
    /// owns a 10-key block in <c>rules/SpellEyeCandy.mes</c> at <c>spellNum*10 + type</c>.</summary>
    public static class SpellFxType
    {
        public const int Casting = 0;              // plays on the caster during the cast animation
        public const int Projectile = 1;           // flies caster → target (spells with "Missile:")
        public const int Destination = 2;          // plays at the target / impact
        public const int SecondaryDestination = 3; // extra impact layer (e.g. Fireflash's burn-mark)
        public const int SecondaryCasting = 4;     // extra caster layer
        public const int Damage = 5;               // plays on the target when the spell's damage lands
        public const int Count = 6;
    }

    /// <summary>
    /// One resolved eye-candy entry (a <c>rules/SpellEyeCandy.mes</c> line → animfx.c <c>AnimFxListEntry</c>):
    /// the animated overlay art + how to play it. <see cref="Loops"/> (mes <c>anim_forever</c>) marks fx that
    /// stay attached and loop until removed — e.g. a maintained buff's glow (Strength of Earth's destination
    /// fx loops on the target for as long as the spell is maintained).
    /// </summary>
    public sealed class SpellFx
    {
        public int ArtNumber = -1;
        public string ArtPath;      // primary .art path (the _F/_B/_U variant matching Layer); null ⇒ none
        public string BackArtPath;  // the _B art when Layer == ForegroundAndBackground (both layers drawn)
        public string[] FlightArtPaths; // of a projectile: four arts, a quarter of the 32 directions in each (MissileArt)
        public int Palette;         // .art palette index to render with (mes "Palette:", 0–3)
        public SpellFxLayer Layer = SpellFxLayer.Foreground;
        public bool Loops;          // anim_forever: loop attached to the object until explicitly removed
        public bool Animates;       // animates or anim_forever queues a native eye-candy animation goal
        public bool Translucent;    // mes "Blend:" != none → additive/translucent compositing
        public int Sound = -1;      // sound file number (mes "Sound:", -1 ⇒ none)
        public int ProjectileSpeed; // mes "Proj Speed:" — path steps per anim tick (engine default 4)
        public int LightColor;      // packed 0xRRGGBB from "Light Color: (r @ g @ b)"; black is valid; LightArtNumber gates presence
        public int LightArtNumber = -1; // "Light:" indexes art/light/light.mes; -1 = absent
        public int ScalePercent = 100; // authored eye-candy scale (animfx.c's eight supported scales)
    }

    /// <summary>
    /// A castable spell — the parsed <c>MagicTechInfo</c> (magictech.h) for one of the 80 magick spells.
    /// Cost is paid in <b>fatigue</b> — Arcanum has no separate mana bar; casting drains the fatigue pool
    /// (magictech.c: <c>critter_fatigue_damage_set</c>, castable until the pool would reach −15).
    /// Damage/heal amounts keep the raw <c>min–max</c> range: when <see cref="DamageScaled"/> (mes
    /// <c>Dmg_Flags: Scaled</c>) the engine does NOT roll — the amount is <c>min + aptitude·(max−min)/100</c>
    /// from the caster's magick aptitude; unscaled amounts roll <c>random(min, max)</c>. See
    /// <see cref="SpellRules"/> for the ported formulas.
    /// </summary>
    public sealed class Spell
    {
        public int Id;
        public string Name;
        public MagickCollege College;
        public int Level;          // 1..5
        public int FatigueCost;    // base cost (mes "Cost:") — see SpellRules.CastCost for race/mastery modifiers
        public bool ChargesFromCells;
        public bool ChargeBeginCost = true;
        public bool Enabled = true;
        public bool IsTech;
        public bool Friendly;
        public bool NoReflect;
        public int NoStack;
        public uint CancelsSpellFlags, CancelsEnvironmentSpellFlags;
        public uint DisallowedCasterSpellFlags, DisallowedTargetSpellFlags, DisallowedTargetCritterFlags;
        public uint ItemTriggers;
        public int CastingAnimation = -1, Missile = -1;
        public readonly SpellTargetParameters[] StageTargets = new SpellTargetParameters[5];
        public readonly List<SpellComponent> Components = new List<SpellComponent>();
        public int MinWillpower;   // required willpower to learn (mes "IQ:", default {6,9,12,15,18} by level)
        public int Range = 99;     // max tiles to the target (engine default 99 when the header has no "Range:")
        public SpellTarget Target = SpellTarget.Other;
        public bool Offensive;     // "Info: aggressive" (or deals damage) — casting makes the target hostile
        public int AoeRadius;      // area radius in tiles (target params "Radius:"); 0 ⇒ single target

        // --- Duration ("Duration: (period @ stat)" + "DurationStatInfo: (level @ modifier)") ---
        // Total seconds = period + max(0, level − casterStat)·modifier; ×2 with college mastery.
        public int DurationPeriod;        // base seconds (0 with a stat ⇒ purely stat-driven)
        public int DurationStat = -1;     // engine STAT_* index scaling the duration (-1 ⇒ fixed)
        public int DurationLevel;         // the stat level the scaling counts down from
        public int DurationModifier = 1;  // seconds added per point below DurationLevel
        public int DurationTriggerCount;  // extra duration ticks (mes "DurationTriggerCount:", default 0)

        // --- Maintenance ("Maintain: (cost @ period)") — the spell persists while the caster keeps paying ---
        public int MaintainCost;    // fatigue per upkeep tick
        public int MaintainPeriod;  // seconds between upkeep ticks; > 0 ⇒ a MAINTAINED spell

        // --- Resistance ("Resist: (stat_x @ value)") — the saving throw ---
        public int ResistStat = -1; // engine STAT_* index of the saving-throw stat (-1 ⇒ no save)
        public int ResistValue;     // save modifier (almost always negative — a penalty on the stat)
        public bool NoResist;       // "No_Resist:" (+4 line) — the spell can't be resisted at all

        // --- Payloads (spelllist.mes "[Begin]" components) ---
        public int HealMin, HealMax;    // HEAL component "Dmg: min-max"
        public bool HealScaled;         // HEAL "Dmg_Flags: Scaled" — amount from aptitude, not a roll
        public int[] DamageMin;         // per-DamageType minimums (null ⇒ no damage); index = our DamageType
        public int[] DamageMax;
        public bool DamageScaled;       // DAMAGE "Dmg_Flags: Scaled"
        public int EffectNum = -1;      // effect.mes number of an EFFECT component (buff/curse); -1 ⇒ none
        public int EffectCount = 1;     // EFFECT "Count: n" — the effect is applied n times (stacked)
        public int SummonProto = -1;    // proto to conjure for a SUMMON component; -1 ⇒ none
        public bool RaisesSpirit;       // an ObjFlag component sets OSF_SPOKEN_WITH_DEAD — Conjure Spirit: a dead
                                        // target becomes a talkable spirit (engine intgame.c: click → talk, not loot)

        /// <summary>Target filters from the <c>[Begin] AoE:</c> flags — see <see cref="TargetFilter"/>.</summary>
        public TargetFilter Filters;

        /// <summary>An MTC_MOVEMENT component with <c>Move_Location: Teleport_Tile</c> (Teleportation): the
        /// cast opens the world map to pick a KNOWN area and teleports there (fatigue charged on confirm —
        /// <c>ChargeBeginCost: 0</c> defers the Begin charge; wmap_ui.c:1930).</summary>
        public bool TeleportsViaWorldmap;

        /// <summary>An ObjFlag component sets <c>OSF_CHARMED</c> (Charm) — a reaction/KOS effect while
        /// maintained (+30 reaction + KOS override on begin, −30 on end; NO follow — magictech.c:4091).</summary>
        public bool SetsCharmed;

        /// <summary>An ObjFlag component sets <c>OSF_MIND_CONTROLLED</c> (Dominate Will / Control Beast) —
        /// the target force-follows the caster while maintained (−50 reaction, critter_follow; end =
        /// critter_disband — magictech.c:4072/4165).</summary>
        public bool SetsMindControlled;

        /// <summary>A self-centred burst (engine <c>Tgt_Self + Tgt_Obj_Radius</c>): the payload lands on the
        /// caster AND spreads over the radius around them (target.c:1168/1205).</summary>
        public bool SelfBurst => Target == SpellTarget.Self && AoeRadius > 0;

        // --- AI usage (spelllist.mes "AI_*:" keys → magictech_build_ai_info): the value is the spell's
        // PRIORITY inside its category (the engine sorts each category's list descending by it);
        // −1 = the AI never uses the spell that way. Defensive2 (the "@ b" half): nonzero ⇒ cast at the
        // ENEMY, zero ⇒ cast on self (mt_ai.c sub_4CC2A0).
        public int AiOffensive = -1;
        public int AiDefensive = -1;
        public int AiDefensive2;
        public int AiSummon = -1;
        public int AiHealLight = -1;
        public int AiHealMedium = -1;
        public int AiHealHeavy = -1;
        public int AiFatigueRecover = -1;
        public int AiFlee = -1;
        public int AiCurePoison = -1;
        public int AiResurrect = -1;

        /// <summary>Eye-candy per <see cref="SpellFxType"/> slot (length 6); a slot is null when the spell
        /// defines no fx there. Resolved from <c>rules/SpellEyeCandy.mes</c> by <see cref="SpellEyeCandyResolver"/>.</summary>
        public SpellFx[] Fx = new SpellFx[SpellFxType.Count];

        public SpellFx CastingFx => Fx[SpellFxType.Casting];
        public SpellFx ProjectileFx => Fx[SpellFxType.Projectile];
        public SpellFx DestinationFx => Fx[SpellFxType.Destination];

        /// <summary>Persists while the caster pays <see cref="MaintainCost"/> fatigue every
        /// <see cref="MaintainPeriod"/> seconds (engine maintenance.period &gt; 0).</summary>
        public bool IsMaintained => MaintainPeriod > 0;

        /// <summary>Expires on a timer (engine duration.period != 0 || duration.stat != -1). Mutually
        /// exclusive with <see cref="IsMaintained"/> in the engine's scheduler.</summary>
        public bool HasDuration => DurationPeriod != 0 || DurationStat != -1;

        public bool HasDamage => DamageMin != null || HasComponent(SpellComponentType.Damage);
        public bool HasHeal => HealMax > 0 || HasComponent(SpellComponentType.Heal);

        private bool HasComponent(SpellComponentType type)
        {
            for (int i = 0; i < Components.Count; i++)
                if (Components[i].Type == type) return true;
            return false;
        }
    }

    /// <summary>The spells a critter knows. (Learning/forgetting + magick-aptitude gating come with chargen.)</summary>
    public sealed class SpellBook
    {
        private readonly List<Spell> _known = new List<Spell>();
        public IReadOnlyList<Spell> Known => _known;

        public bool Knows(Spell s) => s != null && Knows(s.Id);

        /// <summary>Whether a spell with the given id (0–79) is known — engine <c>spell_is_known</c> (SCT_KNOWS_SPELL).</summary>
        public bool Knows(int spellId)
        {
            for (int i = 0; i < _known.Count; i++) if (_known[i] != null && _known[i].Id == spellId) return true;
            return false;
        }
        public void Learn(Spell s) { if (s != null && !Knows(s.Id)) _known.Add(s); }
        public bool Forget(Spell s) => s != null && _known.RemoveAll(x => x.Id == s.Id) != 0;

        public void RemoveAboveRank(int college, int rank)
            => _known.RemoveAll(s => s.Id >= 0 && s.Id < 80 && s.Id / 5 == college && s.Id % 5 >= rank);
    }
}
