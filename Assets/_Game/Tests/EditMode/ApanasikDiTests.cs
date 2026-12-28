using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using ApanasikDI;
using UnityEngine;
using UnityEngine.TestTools;

namespace Arcanum.Formats.Tests
{
    /// <summary>What the container promises: nothing is made up, a scope goes as a whole with what it made, and a pool lends
    /// each object to one at a time.</summary>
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

            container.RegisterSingleton<INotRegistered>(_ => throw new NullReferenceException("factory bug"));
            Assert.Throws<NullReferenceException>(() => container.TryResolve(out INotRegistered _),
                "a registered type whose factory throws must not masquerade as 'not registered'");
        }

        [Test]
        public void Resolve_AClassThatNobodyRegisteredIsAnErrorThatNamesIt()
        {
            using var container = new Container("session");
            Assert.IsFalse(container.TryResolve(out Dep _));
            var fault = Assert.Throws<InvalidOperationException>(() => container.Resolve<Dep>());
            Assert.AreEqual("Dep is not registered in 'session'.", fault.Message);

            container.RegisterSingleton<Consumer, Consumer>();
            fault = Assert.Throws<InvalidOperationException>(() => container.Resolve<Consumer>());
            Assert.AreEqual("Dep is not registered in 'session'. Asked for by Consumer", fault.Message);
        }

        private sealed class Wanting
        {
            [Inject] public INotRegistered Missing;
            [Inject] public Dep Dep;
            [Inject(optional: true)] public Consumer Perhaps;
            [Inject] public Named AlsoMissing { get; set; }
        }

        [Test]
        public void InjectInto_ServesWhatItCanAndNamesEverythingElse()
        {
            using var container = new Container();
            container.RegisterSingleton(new Dep());
            var wanting = new Wanting();
            string message = Assert.Throws<InvalidOperationException>(() => container.InjectInto(wanting)).Message;
            StringAssert.Contains("Wanting.Missing: INotRegistered is not registered", message);
            StringAssert.Contains("Wanting.AlsoMissing: Named is not registered", message);
            StringAssert.DoesNotContain("Perhaps", message);
            Assert.IsNotNull(wanting.Dep, "one that is missing does not keep the others from it");
            Assert.IsNull(wanting.Perhaps, "an optional one stays empty: no private instance is made up for it");
        }

        [Test]
        public void Create_MakesAClassThatIsNotRegistered()
        {
            using var container = new Container();
            container.RegisterSingleton(new Dep());
            Assert.IsNotNull(container.Create<Consumer>().Dep);
            Assert.AreNotSame(container.Create<Consumer>(), container.Create<Consumer>());
            Assert.IsNotNull(container.Create<Holder>().Field, "its marked members too");
        }

        [Test]
        public void RegisterTransient_GivesEverybodyTheirOwn()
        {
            using var container = new Container();
            container.RegisterSingleton(new Dep());
            container.RegisterTransient(c => new Consumer(c.Resolve<Dep>()));
            Assert.AreNotSame(container.Resolve<Consumer>(), container.Resolve<Consumer>());
            container.RegisterTransient<Consumer, Consumer>();
            Assert.AreNotSame(container.Resolve<Consumer>(), container.Resolve<Consumer>());
        }

        private sealed class Chicken
        {
            public Chicken(Egg _)
            {
            }
        }

        private sealed class Egg
        {
            public Egg(Chicken _)
            {
            }
        }

        [Test]
        public void Resolve_TwoThatNeedEachOtherAreNamedInsteadOfGoingRoundForEver()
        {
            using var container = new Container();
            container.RegisterSingleton<Chicken, Chicken>().RegisterTransient<Egg, Egg>();
            for (int again = 0; again < 2; again++)
                StringAssert.Contains("Chicken > Egg > Chicken", Assert.Throws<InvalidOperationException>(() => container.Resolve<Chicken>()).Message);
        }

        private sealed class Left
        {
            [Inject] public Right Right;
        }

        private sealed class Right
        {
            [Inject] public Left Left;
        }

        [Test]
        public void Resolve_TwoThatNameEachOtherInTheirMembersAreServed()
        {
            using var container = new Container();
            container.RegisterSingleton<Left, Left>().RegisterSingleton(_ => new Right());
            var left = container.Resolve<Left>();
            Assert.AreSame(left, left.Right.Left);
        }

        private sealed class Closing : IDisposable
        {
            private readonly List<string> _log;
            private readonly string _name;

            public Closing(List<string> log, string name)
            {
                _log = log;
                _name = name;
            }

            public void Dispose()
            {
                _log.Add(_name);
                if (_name == "torn") throw new InvalidOperationException("torn");
            }
        }

        private sealed class Outer { }

        private sealed class Middle { }

        [Test]
        public void Dispose_TakesWhatItMadeTheLastOneFirstAndLeavesWhatItWasGiven()
        {
            var log = new List<string>();
            var container = new Container();
            container.RegisterSingleton(new Closing(log, "given"));
            container.RegisterSingleton<IDisposable>(_ => new Closing(log, "first"));
            container.RegisterSingleton<IDisposable>(_ => new Closing(log, "torn"));
            container.RegisterSingleton<IDisposable>(_ => new Closing(log, "last"));
            container.RegisterSingleton<IFormattable>(_ => throw new InvalidOperationException("never asked for, never made"));
            Assert.AreEqual(3, container.ResolveAll<IDisposable>().Count);
            container.Resolve<Closing>();

            LogAssert.Expect(LogType.Exception, "InvalidOperationException: torn");
            container.Dispose();
            container.Dispose();
            CollectionAssert.AreEqual(new[] { "last", "torn", "first" }, log, "one that throws does not keep the others");
            Assert.Throws<ObjectDisposedException>(() => container.Resolve<Closing>());
        }

        [Test]
        public void Scope_AsksFurtherOutAndGoesAsAWhole()
        {
            var log = new List<string>();
            var session = new Container("session");
            session.RegisterSingleton(_ => new Outer());
            session.RegisterSingleton<IDisposable>(_ => new Closing(log, "session"));
            session.Resolve<IDisposable>();
            Container map = session.CreateScope("map"), fight = map.CreateScope("fight");
            map.RegisterSingleton(_ => new Middle());
            map.RegisterSingleton<IDisposable>(_ => new Closing(log, "map"));
            fight.RegisterSingleton<IDisposable>(_ => new Closing(log, "fight"));
            fight.Resolve<IDisposable>();
            map.Resolve<IDisposable>();

            Assert.AreSame(session.Resolve<Outer>(), fight.Resolve<Outer>());
            Assert.AreSame(map.Resolve<Middle>(), fight.Resolve<Middle>());
            Assert.IsFalse(session.TryResolve(out Middle _), "what is outside knows nothing of what is inside");
            Assert.AreEqual(3, fight.ResolveAll<IDisposable>().Count);
            Assert.AreEqual("Dep is not registered in 'session/map/fight'.", Assert.Throws<InvalidOperationException>(() => fight.Resolve<Dep>()).Message);

            map.Dispose();
            CollectionAssert.AreEqual(new[] { "fight", "map" }, log);
            Assert.Throws<ObjectDisposedException>(() => fight.Resolve<Outer>());
            session.CreateScope("map").Resolve<Outer>();
            session.Dispose();
            CollectionAssert.AreEqual(new[] { "fight", "map", "session" }, log);
        }

        [Test]
        public void Scope_AServiceFurtherOutNeverHoldsOneFromWithin()
        {
            using var session = new Container("session");
            session.RegisterSingleton<Consumer, Consumer>();
            Container map = session.CreateScope("map");
            map.RegisterSingleton(new Dep());
            Assert.Throws<InvalidOperationException>(() => map.Resolve<Consumer>(), "it would outlive the map it was served from");

            session.RegisterTransient<Consumer, Consumer>();
            Assert.AreSame(map.Resolve<Dep>(), map.Resolve<Consumer>().Dep, "one that is made for the map may");
        }

        private sealed class ServedComponent : MonoBehaviour
        {
            [Inject] public Dep Dep;
        }

        [Test]
        public void ComponentFactory_ServesFromTheScopeItIsAskedFrom()
        {
            using var session = new Container("session");
            Container map = session.CreateScope("map");
            map.RegisterSingleton(new Dep());
            var made = map.Resolve<ComponentFactory>().Make<ServedComponent>("served");
            try
            {
                Assert.AreSame(map.Resolve<Dep>(), made.Dep);
                Assert.IsTrue(made.gameObject.activeSelf);
                Assert.AreSame(made.Dep, map.Resolve<ComponentFactory>().Add<ServedComponent>(made.gameObject).Dep);
                Assert.Throws<InvalidOperationException>(() => session.Resolve<ComponentFactory>().Add<ServedComponent>(made.gameObject));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(made.gameObject);
            }
        }

        [Test]
        public void Pool_ALeaseGivenBackTwiceDoesNotTakeTheObjectFromTheNextOne()
        {
            using var container = new Container();
            container.RegisterPooled(_ => new Thing(), onRent: t => t.Active = true, onReturn: t => t.Active = false);
            Pooled<Thing> first = container.ResolvePooled<Thing>();
            first.Dispose();
            first.Dispose();
            Assert.AreEqual(1, container.Resolve<IObjectPool<Thing>>().Count);

            Pooled<Thing> second = container.ResolvePooled<Thing>();
            first.Dispose();
            Assert.IsTrue(second.Value.Active, "it is lent to somebody else by now");
            Assert.AreNotSame(second.Value, container.ResolvePooled<Thing>().Value);
        }

        /// <summary>A scene is injected once, before its first Start. A component that asks for services and is added later by
        /// hand would keep empty fields without a word, so those have to come from a <see cref="ComponentFactory"/>.</summary>
        [Test]
        public void ComponentsThatAskForServices_AreNotAddedByHand()
        {
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            bool Asks(Type type)
            {
                for (; type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                    if (type.GetMembers(Flags).Any(member => member.IsDefined(typeof(InjectAttribute), false))) return true;
                return false;
            }

            HashSet<string> asking = typeof(Arcanum.Runtime.World.ArcanumSectorDemo).Assembly.GetTypes()
                .Where(type => typeof(MonoBehaviour).IsAssignableFrom(type) && Asks(type)).Select(type => type.Name).ToHashSet();
            CollectionAssert.IsSupersetOf(asking, new[] { "ArcanumSectorDemo", "InventoryWindow", "PlayerController" });

            var byHand = new List<string>();
            foreach (string file in Directory.GetFiles(Path.Combine(Application.dataPath, "_Game/Scripts"), "*.cs", SearchOption.AllDirectories))
                foreach (Match added in Regex.Matches(File.ReadAllText(file), @"AddComponent<(?:\w+\.)*(\w+)>|new GameObject\([^;]*typeof\((?:\w+\.)*(\w+)\)"))
                    if (asking.Contains(added.Groups[1].Value) || asking.Contains(added.Groups[2].Value))
                        byHand.Add($"{Path.GetFileName(file)}: {added.Value}");
            CollectionAssert.IsEmpty(byHand);
        }

        [Test]
        public void Pool_WarmUp_ParksItemsWithoutRenting()
        {
            int rented = 0;
            using var container = new Container();
            container.RegisterPooled<Thing>(_ => new Thing(), initial: 2, onRent: _ => rented++);
            Assert.AreEqual(0, rented, "warm-up fills the pool without firing the rent hook");
        }

        [Test]
        public void Pool_DiscardsWhatItDoesNotKeep()
        {
            var discarded = new System.Collections.Generic.List<Thing>();
            var container = new Container();
            container.RegisterPooled<Thing>(_ => new Thing(), capacity: 1, onDiscard: discarded.Add);
            Pooled<Thing> first = container.ResolvePooled<Thing>(), second = container.ResolvePooled<Thing>(), late = container.ResolvePooled<Thing>();
            Thing kept = first.Value, extra = second.Value, outlived = late.Value;
            first.Dispose();
            Assert.IsEmpty(discarded, "one of them fits in");
            second.Dispose();
            CollectionAssert.AreEqual(new[] { extra }, discarded, "over the capacity");
            container.Dispose();
            CollectionAssert.AreEqual(new[] { extra, kept }, discarded, "the pool goes with what lies in it");
            late.Dispose();
            CollectionAssert.AreEqual(new[] { extra, kept, outlived }, discarded, "a lease that outlived the pool");
        }
    }
}
