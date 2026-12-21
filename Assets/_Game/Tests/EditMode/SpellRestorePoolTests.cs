using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SpellRestorePoolTests
    {
        [Test]
        public void IndependentOverlayReplacement_DoesNotHealThroughIntermediatePoolClamp()
        {
            var actor = new NpcCharacter(null, CritterStats.Default(), 0);
            actor.Effects.Add(new Effect { Cause = EffectCause.Spell, MaxHpDelta = 20 });
            actor.Stats.HpDamage = actor.Stats.MaxHp - 1;
            actor.Stats.FatigueDamage = 12;
            int damage = actor.Stats.HpDamage;
            List<ActiveEffectRecord> saved = SpellSaveMapper.CaptureEffects(actor);

            SpellSaveMapper.RestoreEffects(saved, actor);

            Assert.That(actor.Stats.HpDamage, Is.EqualTo(damage));
            Assert.That(actor.Stats.Hp, Is.EqualTo(1));
            Assert.That(actor.Stats.FatigueDamage, Is.EqualTo(12));
        }

        [Test]
        public void GraphBindings_PreserveSavedDamageUntilAllPoolModifiersAreRestored()
        {
            var go = new GameObject("restore pool target");
            try
            {
                WorldObject body = go.AddComponent<WorldObject>();
                body.Type = ObjectType.Npc;
                body.Oid = "target";
                body.Critter = new NpcCharacter(body, CritterStats.Default(), 0);
                body.Critter.Stats.HpDamage = 45; // saved with both +10 pool effects: MaxHp 50
                var spell = new Spell { Id = 12, DurationPeriod = 60 };
                var record = new ActiveSpellRecord { Id = 1, Spell = 12, TargetOid = body.Oid };
                for (int i = 0; i < 2; i++)
                    record.Effects.Add(new SpellEffectRecord
                    {
                        TargetOid = body.Oid,
                        Effect = SpellSaveMapper.CaptureEffect(new Effect { Cause = EffectCause.Spell, MaxHpDelta = 10 }),
                    });

                SpellSaveMapper.RestoreRun(record, new SpellMaintenance(), id => spell, oid => body);

                Assert.That(body.Critter.Stats.MaxHp, Is.EqualTo(50));
                Assert.That(body.Critter.Stats.HpDamage, Is.EqualTo(45));
                Assert.That(body.Critter.Stats.Hp, Is.EqualTo(5));
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
