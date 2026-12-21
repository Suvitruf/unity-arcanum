using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ApanasikDI;
using UnityEngine;
using UnityEngine.TestTools;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the DI pool contract: the rent hook fires on EVERY rent (fresh AND reused items) —
    /// a reused item must not come back still in its onReturn state.</summary>
    public class ApanasikDiTests
    {
        private sealed class Thing
        {
            public bool Active;
        }

        [Test]
        public void Pool_RentHook_FiresForReusedItems()
        {
            int created = 0;
            using var container = new Container();
            container.RegisterPooled<Thing>(
                _ => { created++; return new Thing(); },
                onRent: t => t.Active = true,
                onReturn: t => t.Active = false);

            Thing first;
            using (Pooled<Thing> lease = container.ResolvePooled<Thing>())
            {
                first = lease.Value;
                Assert.IsTrue(first.Active, "fresh rent must run onRent");
            } // lease returns → onReturn parks it

            Assert.IsFalse(first.Active, "returned item is parked by onReturn");

            using (Pooled<Thing> lease = container.ResolvePooled<Thing>())
            {
                Assert.AreSame(first, lease.Value, "the pooled item is reused");
                Assert.IsTrue(lease.Value.Active, "REUSED rent must run onRent too (the fixed bug)");
            }
            Assert.AreEqual(1, created, "reuse must not re-create");
        }

        private sealed class Dep { }

        private sealed class Consumer
        {
            public readonly Dep Dep;
            public Consumer(Dep dep) => Dep = dep;
        }

        private sealed class Named
        {
            public readonly string Name;
            public readonly Dep Dep;
            public Named(string name, Dep dep) { Name = name; Dep = dep; }
        }

        private sealed class CustomConsumerFactory : IFactory<Consumer>
        {
            public Consumer Create() => new Consumer(null); // marker: came from the custom factory
        }

        [Test]
        public void Factory_OpenGeneric_CreatesWithInjectedDependencies()
        {
            using var container = new Container().EnableFactorySupport();
            container.RegisterSingleton(new Dep());

            IFactory<Consumer> factory = container.Resolve<IFactory<Consumer>>();
            Consumer made = factory.Create();
            Assert.IsNotNull(made.Dep, "the factory constructs through the container");
        }

        [Test]
        public void Factory_WithArg_PassesTheArgAndInjectsTheRest()
        {
            using var container = new Container().EnableFactorySupport();
            var dep = new Dep();
            container.RegisterSingleton(dep);

            IFactory<string, Named> factory = container.Resolve<IFactory<string, Named>>();
            Named made = factory.Create("bob");
            Assert.AreEqual("bob", made.Name, "the runtime argument fills the first parameter");
            Assert.AreSame(dep, made.Dep, "the remaining parameters resolve from the container");
        }

        [Test]
        public void Factory_ClosedRegistration_WinsOverTheOpenGeneric()
        {
            using var container = new Container().EnableFactorySupport();
            container.RegisterSingleton(new Dep());
            container.RegisterSingleton<IFactory<Consumer>>(new CustomConsumerFactory());

            IFactory<Consumer> factory = container.Resolve<IFactory<Consumer>>();
            Assert.IsInstanceOf<CustomConsumerFactory>(factory, "an explicit closed registration shadows the open-generic binding");
            Assert.IsNull(factory.Create().Dep);
        }

        private sealed class Holder
        {
            [Inject] public Dep Field;
        }

        [Test]
        public void InjectInto_IsIdempotentPerInstance()
        {
            using var container = new Container();
            container.RegisterSingleton(new Dep());

            var holder = new Holder();
            container.InjectInto(holder);
            Assert.IsNotNull(holder.Field);

            holder.Field = null;           // simulate external mutation…
            container.InjectInto(holder);  // …the recursion guard must keep the second pass a no-op
            Assert.IsNull(holder.Field, "an already-injected instance is not re-injected");
        }

        private class BaseThing
        {
            [Inject] private Dep _baseDep; // PRIVATE and declared in the BASE — the historical blind spot
            public Dep BaseDep => _baseDep;
        }

        private sealed class DerivedThing : BaseThing { }

        [Test]
        public void InjectInto_ReachesPrivateBaseClassFields()
        {
            using var container = new Container();
            container.RegisterSingleton(new Dep());
            var derived = new DerivedThing();
            container.InjectInto(derived);
            Assert.IsNotNull(derived.BaseDep, "private [Inject] fields declared in base classes must inject");
        }

        private interface INotRegistered { }

        [Test]
        public void TryResolve_FalseForUnregistered_ButConstructionBugsPropagate()
        {
            using var container = new Container();
            Assert.IsFalse(container.TryResolve(out INotRegistered _), "unregistered interface → false");

            container.RegisterFactory<INotRegistered>(_ => throw new NullReferenceException("factory bug"));
            Assert.Throws<NullReferenceException>(() => container.TryResolve(out INotRegistered _),
                "a registered type whose factory throws must not masquerade as 'not registered'");
        }

        [Test]
        public void ImplicitSelfBinding_WarnsOnce_AndStrictModeThrows()
        {
            using (var lenient = new Container())
            {
                LogAssert.Expect(LogType.Warning,
                    "[DI] 'Dep' is not registered — implicitly constructing a private instance. " +
                    "Register it if a shared instance was intended.");
                Assert.IsNotNull(lenient.Resolve<Dep>()); // fabricates, loudly
                Assert.IsNotNull(lenient.Resolve<Dep>()); // second fabrication doesn't warn again
            }

            using var strict = new Container { StrictRegistration = true };
            Assert.Throws<InvalidOperationException>(() => strict.Resolve<Dep>());
        }

        /// <summary>The late-injection tripwire: scene injection happens ONCE at boot, so a runtime-spawned
        /// MonoBehaviour with [Inject] members silently keeps them null. Every type that declares [Inject]
        /// must be on this reviewed list — adding one means you have made sure it is scene-placed under the
        /// initializer's scan (or created through PrefabFactory).</summary>
        [Test]
        public void InjectBearingMonoBehaviours_AreOnTheReviewedList()
        {
            var reviewed = new HashSet<string>
            {
                "ArcanumSectorDemo", "BaseWindow", "CharacterSheetWindow", "DayNightClock", "HudButton",
                "InterfaceHud", "InventoryWindow", "LocalMapWindow", "LogbookWindow", "MainMenuWindow",
                "SpellTray", "TurnBar", "TurnOrderBar", "WorldMapWindow", "CraftingWindow", "CharacterCreationWindow",
                // Editor-built scene window; GameInitializer injects inactive windows before WindowsManager.Start.
                // Prefab generation/scene placement remains a separate build-integration check.
                "WrittenWindow", "FateWindow",
                // Children of editor-built MainInterfaceHud; present during the boot scene injection sweep.
                "MaintainedSpellBar", "FollowerPanel", "TouchActionMenu", "SkillTray", "HotkeyBar", "QuantityTray",
            };

            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var found = typeof(Arcanum.Runtime.World.ArcanumSectorDemo).Assembly.GetTypes()
                .Where(t => typeof(MonoBehaviour).IsAssignableFrom(t))
                .Where(t => t.GetFields(Flags).Any(f => f.IsDefined(typeof(InjectAttribute), false))
                         || t.GetProperties(Flags).Any(p => p.IsDefined(typeof(InjectAttribute), false)))
                .Select(t => t.Name)
                .ToHashSet();

            Assert.IsTrue(found.SetEquals(reviewed),
                "MonoBehaviours declaring [Inject] changed. New: [" + string.Join(", ", found.Except(reviewed)) +
                "]; removed: [" + string.Join(", ", reviewed.Except(found)) + "]. " +
                "Scene injection runs once at boot — make sure a new type is scene-placed (or PrefabFactory-" +
                "created), then update the reviewed list here.");
        }

        [Test]
        public void Pool_WarmUp_ParksItemsWithoutRenting()
        {
            int rented = 0;
            using var container = new Container();
            container.RegisterPooled<Thing>(_ => new Thing(), initial: 2, onRent: _ => rented++);
            Assert.AreEqual(0, rented, "warm-up fills the pool without firing the rent hook");
        }
    }
}
