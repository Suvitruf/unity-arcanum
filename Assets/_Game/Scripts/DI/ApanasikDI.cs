using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ApanasikDI
{
    public enum ServiceLifetime { Singleton, Transient, Pooled }

    [AttributeUsage(AttributeTargets.Constructor | AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Parameter)]
    public sealed class InjectAttribute : Attribute
    {
        public bool Optional { get; }
        public InjectAttribute(bool optional = false) => Optional = optional;
    }

    public interface IContainer : IDisposable
    {
        T Resolve<T>();
        bool TryResolve<T>(out T value);
        object Resolve(Type t);
        IEnumerable<T> ResolveAll<T>();

        // Pooled retrieval (returns a lease that auto-returns to pool on Dispose)
        Pooled<T> ResolvePooled<T>();
    }

    public interface IObjectPool<T>
    {
        T Get();
        void Return(T item);
        int Count { get; }
    }

    public readonly struct Pooled<T> : IDisposable
    {
        private readonly IObjectPool<T> _pool;
        public T Value { get; }
        internal Pooled(IObjectPool<T> pool, T value)
        {
            _pool = pool;
            Value = value;
        }
        public void Dispose() => _pool?.Return(Value);
    }

    public interface IFactory<T>
    {
        T Create();
    }

    public interface IFactory<TArg, T>
    {
        T Create(TArg arg);
    }

    internal sealed class ServiceDescriptor
    {
        public Type ServiceType { get; }
        public ServiceLifetime Lifetime { get; }
        public Func<Container, object> Factory { get; }
        public object SingletonInstance; // cached
        public object Tag; // optional extra (e.g., pool)

        public ServiceDescriptor(Type serviceType, ServiceLifetime lifetime, Func<Container, object> factory)
        {
            ServiceType = serviceType;
            Lifetime = lifetime;
            Factory = factory;
        }
    }

    public sealed class Container : IContainer
    {
        private readonly Dictionary<Type, List<ServiceDescriptor>> _map = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Delegate> _bakedCache = new();

        /// <summary>One reflected injection plan per TYPE (fields/properties bearing [Inject], hierarchy
        /// included) — instances share it, so injecting 500 objects of one type reflects once, and types
        /// with no [Inject] members return through the cached Empty plan without touching reflection.
        /// Static: plans are pure type metadata, container-independent.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, InjectionPlan> PlanCache = new();

        private sealed class InjectionPlan
        {
            public static readonly InjectionPlan Empty = new InjectionPlan(
                Array.Empty<(FieldInfo, bool)>(), Array.Empty<(PropertyInfo, bool)>());

            public readonly (FieldInfo Field, bool Optional)[] Fields;
            public readonly (PropertyInfo Property, bool Optional)[] Properties;
            public bool IsEmpty => Fields.Length == 0 && Properties.Length == 0;

            public InjectionPlan((FieldInfo, bool)[] fields, (PropertyInfo, bool)[] properties)
            {
                Fields = fields;
                Properties = properties;
            }
        }

        private static InjectionPlan GetPlan(Type type) => PlanCache.GetOrAdd(type, t =>
        {
            // Walk the inheritance chain with DeclaredOnly: plain GetFields on the runtime type OMITS
            // private fields declared in base classes (e.g. BaseWindow's [Inject]s on derived windows).
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            List<(FieldInfo, bool)> fields = null;
            List<(PropertyInfo, bool)> properties = null;
            for (var cur = t; cur != null && cur != typeof(object) && cur != typeof(MonoBehaviour); cur = cur.BaseType)
            {
                foreach (var f in cur.GetFields(Flags))
                {
                    var inj = f.GetCustomAttribute<InjectAttribute>();
                    if (inj != null) (fields ??= new List<(FieldInfo, bool)>()).Add((f, inj.Optional));
                }
                foreach (var p in cur.GetProperties(Flags))
                {
                    var inj = p.GetCustomAttribute<InjectAttribute>();
                    if (inj != null && p.CanWrite) (properties ??= new List<(PropertyInfo, bool)>()).Add((p, inj.Optional));
                }
            }
            if (fields == null && properties == null) return InjectionPlan.Empty;
            return new InjectionPlan(
                fields?.ToArray() ?? Array.Empty<(FieldInfo, bool)>(),
                properties?.ToArray() ?? Array.Empty<(PropertyInfo, bool)>());
        });

        // Tracks already-injected instances (recursion guard). A ConditionalWeakTable, NOT a HashSet:
        // weak keys let destroyed windows/NPCs be collected instead of being retained by the container
        // for the app's lifetime, and its reference identity avoids UnityEngine.Object's overloaded
        // Equals (the native alive-check) during lookups.
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> _injected = new();

        private bool _disposed;
        private readonly HashSet<Type> _implicitWarned = new();

        /// <summary>When true, resolving an unregistered type ALWAYS throws — no implicit self-binding.
        /// Default keeps the lenient behaviour but logs a warning per fabricated type, because a silently
        /// constructed private instance (e.g. a second GameState) is a classic hidden-state bug.</summary>
        public bool StrictRegistration;

        public void InjectInto(object obj) => InjectMembers(obj);

        public Container RegisterSingleton<TService>(TService instance)
        {
            var sd = new ServiceDescriptor(typeof(TService), ServiceLifetime.Singleton, _ => instance) { SingletonInstance = instance };
            Add(sd);
            return this;
        }

        public Container RegisterSingleton(Type serviceType, object instance)
        {
            var sd = new ServiceDescriptor(serviceType, ServiceLifetime.Singleton, _ => instance) { SingletonInstance = instance };
            Add(sd);
            return this;
        }

        public Container RegisterSingleton<TService, TImpl>() where TImpl : TService
            => RegisterFactory<TService>(c => c.Construct(typeof(TImpl)));

        public Container RegisterTransient<TService, TImpl>() where TImpl : TService
            => RegisterFactory<TService>(_ => Construct(typeof(TImpl)), ServiceLifetime.Transient);

        public Container RegisterTransient<TService>(Func<IContainer, TService> factory)
            => RegisterFactory<TService>(c => factory(c));

        public Container RegisterFactory<TService>(Func<Container, object> factory, ServiceLifetime lifetime = ServiceLifetime.Singleton)
        {
            var sd = new ServiceDescriptor(typeof(TService), lifetime, factory);
            Add(sd);
            return this;
        }

        public Container RegisterPooled<TService>(Func<Container, TService> creator, int initial = 0, int capacity = 64, Action<TService> onRent = null, Action<TService> onReturn = null)
        {
            // onRent lives in the pool's Get() so it fires for REUSED items too, not only fresh ones —
            // wrapping it into the creator (as before) skipped the hook whenever the bag had an item,
            // handing out rented objects still in their onReturn state (e.g. deactivated vfx).
            var pool = new SimplePool<TService>(() => creator(this), onReturn, capacity, onRent);

            // Warm up
            for (int i = 0; i < initial; i++) pool.Return(creator(this));

            var sd = new ServiceDescriptor(typeof(TService), ServiceLifetime.Pooled, _ => pool.Get()) { Tag = pool };
            Add(sd);
            return this;
        }

        // Convenience overload where the container constructs TImpl via DI
        public Container RegisterPooled<TService, TImpl>(int initial = 0, int capacity = 64, Action<TImpl> onRent = null, Action<TImpl> onReturn = null) where TImpl : TService
        {
            return RegisterPooled<TService>(c => (TService)c.Construct(typeof(TImpl)), initial, capacity, x => onRent?.Invoke((TImpl)x), x => onReturn?.Invoke((TImpl)x));
        }

        // Register factory interfaces so you can resolve IFactory<...>
        public Container EnableFactorySupport()
        {
            // IFactory<T>
            RegisterFactory(typeof(IFactory<>), (c, closedTypeArgs) =>
            {
                var tOut = closedTypeArgs[0];
                var factoryType = typeof(FactoryImpl<>).MakeGenericType(tOut);
                return Activator.CreateInstance(factoryType, this);
            }, ServiceLifetime.Transient);

            // IFactory<TArg, T>
            RegisterFactory(typeof(IFactory<,>), (c, closedTypeArgs) =>
            {
                var tArg = closedTypeArgs[0]; var tOut = closedTypeArgs[1];
                var factoryType = typeof(FactoryImpl<,>).MakeGenericType(tArg, tOut);
                return Activator.CreateInstance(factoryType, this);
            }, ServiceLifetime.Transient);

            return this;
        }

        // -------- Resolve API --------
        public T Resolve<T>() => (T)Resolve(typeof(T));

        /// <summary>False when the type has no way to resolve (not registered, no implicit binding).
        /// A registered type whose FACTORY throws propagates the exception — a construction bug must not
        /// masquerade as "not registered".</summary>
        public bool TryResolve<T>(out T value)
        {
            if (!CanResolve(typeof(T)))
            {
                value = default;
                return false;
            }
            value = Resolve<T>();
            return true;
        }

        public object Resolve(Type t)
        {
            // An explicit registration for the CLOSED type always wins.
            if (_map.TryGetValue(t, out var list) && list.Count > 0)
                return GetFromDescriptor(list.Last(), t); // last registration wins

            // Open-generic bindings (IFactory<> / IFactory<,>), closed on demand. These route through
            // the open-generic overload — the plain one would hit the deliberate NotSupported stub.
            if (t.IsGenericType && _map.TryGetValue(t.GetGenericTypeDefinition(), out var generics))
                return GetFromDescriptor(generics.Last(), t, isOpenGeneric: true);

            // Implicit self-binding: construct concrete types without registration. Loud, because the
            // caller gets a PRIVATE instance — if a shared one was meant, it must be registered.
            if (!StrictRegistration && !t.IsAbstract && !t.IsInterface)
            {
                if (_implicitWarned.Add(t))
                    Debug.LogWarning($"[DI] '{t.Name}' is not registered — implicitly constructing a private instance. " +
                                     "Register it if a shared instance was intended.");
                return Construct(t);
            }

            throw new InvalidOperationException($"Type not registered: {t}");
        }

        public IEnumerable<T> ResolveAll<T>()
        {
            var t = typeof(T);
            if (!_map.TryGetValue(t, out var list)) yield break;
            foreach (var sd in list)
                yield return (T)GetFromDescriptor(sd, t);
        }

        public Pooled<T> ResolvePooled<T>()
        {
            var t = typeof(T);
            if (!_map.TryGetValue(t, out var list))
                throw new InvalidOperationException($"No registrations for pooled type {t}");
            var sd = list.Last();
            if (sd.Lifetime != ServiceLifetime.Pooled)
                throw new InvalidOperationException($"Type {t} is not registered as pooled");
            var pool = (IObjectPool<T>)sd.Tag;
            var item = (T)sd.Factory(this);
            return new Pooled<T>(pool, item);
        }

        // -------- Core mechanics --------
        private void Add(ServiceDescriptor sd)
        {
            if (!_map.TryGetValue(sd.ServiceType, out var list))
                _map[sd.ServiceType] = list = new List<ServiceDescriptor>();
            list.Add(sd);
        }

        private object GetFromDescriptor(ServiceDescriptor sd, Type requestedType)
        {
            switch (sd.Lifetime)
            {
                case ServiceLifetime.Singleton:
                    return sd.SingletonInstance ??= sd.Factory(this);
                case ServiceLifetime.Transient:
                    return sd.Factory(this);
                case ServiceLifetime.Pooled:
                    return sd.Factory(this); // Raw object; prefer ResolvePooled<T>() for lease semantics
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        internal object Construct(Type t)
        {
            var m = t.GetMethod("__ApanasikDI_BakedCreate", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (m != null && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Container))
            {
                var del = (Func<Container, object>)_bakedCache.GetOrAdd(t, _ => (Func<Container, object>)m.CreateDelegate(typeof(Func<Container, object>)));
                return del(this);
            }

            // Choose constructor: [Inject] wins; else the greediest resolvable
            var ctors = t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (ctors.Length == 0)
                throw new InvalidOperationException($"Type {t} has no accessible constructors");

            ConstructorInfo chosen = ctors.FirstOrDefault(c => c.GetCustomAttribute<InjectAttribute>() != null);
            if (chosen == null)
            {
                // Sort by parameter count desc
                foreach (var c in ctors.OrderByDescending(c => c.GetParameters().Length))
                {
                    if (CanSatisfy(c)) { chosen = c; break; }
                }
            }
            if (chosen == null) throw new InvalidOperationException($"No satisfiable constructor for {t}");

            var args = BuildArgs(chosen.GetParameters());
            var obj = chosen.Invoke(args);
            InjectMembers(obj);
            return obj;
        }

        private bool CanSatisfy(ConstructorInfo ctor)
        {
            foreach (var p in ctor.GetParameters())
            {
                var optional = p.GetCustomAttribute<InjectAttribute>()?.Optional == true;
                if (optional) continue;
                if (!CanResolve(p.ParameterType)) return false;
            }
            return true;
        }

        private bool CanResolve(Type t)
        {
            if (_map.ContainsKey(t)) return true;
            if (t.IsGenericType && _map.ContainsKey(t.GetGenericTypeDefinition())) return true;
            if (!t.IsAbstract && !t.IsInterface) return true; // implicit self-binding
            return false;
        }

        private object[] BuildArgs(ParameterInfo[] parameters)
        {
            var args = new object[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                var p = parameters[i];
                var optional = p.GetCustomAttribute<InjectAttribute>()?.Optional == true;
                if (optional && !CanResolve(p.ParameterType))
                {
                    args[i] = p.HasDefaultValue ? p.DefaultValue : GetDefault(p.ParameterType);
                    continue;
                }
                args[i] = Resolve(p.ParameterType);
            }
            return args;
        }

        private void InjectMembers(object obj)
        {
            if (obj == null) return;

            InjectionPlan plan = GetPlan(obj.GetType());
            if (plan.IsEmpty) return; // nothing to inject — cached Empty, and the guard table stays small

            // Skip if already injected (prevents infinite loops and ensures recursive injection).
            if (_injected.TryGetValue(obj, out _)) return;
            _injected.Add(obj, null);

            foreach ((FieldInfo f, bool optional) in plan.Fields)
            {
                if (!CanResolve(f.FieldType))
                {
                    if (optional) continue;
                    throw new InvalidOperationException($"Cannot inject field {f.Name} of {f.DeclaringType}");
                }
                var resolved = Resolve(f.FieldType);
                f.SetValue(obj, resolved);
                InjectMembers(resolved); // recursively inject into the resolved dependency
            }
            foreach ((PropertyInfo p, bool optional) in plan.Properties)
            {
                if (!CanResolve(p.PropertyType))
                {
                    if (optional) continue;
                    throw new InvalidOperationException($"Cannot inject property {p.Name} of {p.DeclaringType}");
                }
                var resolved = Resolve(p.PropertyType);
                p.SetValue(obj, resolved);
                InjectMembers(resolved); // recursively inject into the resolved dependency
            }
        }

        private static object GetDefault(Type t) => t.IsValueType ? Activator.CreateInstance(t) : null;

        public void Dispose()
        {
            if (_disposed) return; _disposed = true;

            foreach (var pair in _map)
            {
                foreach (var sd in pair.Value)
                {
                    if (sd.SingletonInstance is IDisposable d1) d1.Dispose();
                    if (sd.Tag is IDisposable d2) d2.Dispose();
                }
            }
            _map.Clear();
        }

        private Container RegisterFactory(Type openGenericService, Func<Container, Type[], object> factory, ServiceLifetime lifetime)
        {
            var sd = new ServiceDescriptor(openGenericService, lifetime, c => throw new NotSupportedException("Use open generic resolver"))
            {
                Tag = factory
            };
            Add(sd);
            return this;
        }

        private object GetFromDescriptor(ServiceDescriptor sd, Type requestedType, bool isOpenGeneric)
        {
            if (isOpenGeneric)
            {
                var factory = (Func<Container, Type[], object>)sd.Tag;
                return factory(this, requestedType.GetGenericArguments());
            }
            return GetFromDescriptor(sd, requestedType);
        }

        private sealed class FactoryImpl<T> : IFactory<T>
        {
            private readonly Container _c;
            public FactoryImpl(Container c) => _c = c;
            public T Create() => (T)_c.Resolve(typeof(T));
        }
        private sealed class FactoryImpl<TArg, T> : IFactory<TArg, T>
        {
            private readonly Container _c;
            public FactoryImpl(Container c) => _c = c;
            public T Create(TArg arg)
            {
                // If T has a ctor accepting TArg, prefer it; else try property/field injection after construct
                var tType = typeof(T);
                var ctor = tType.GetConstructors().OrderByDescending(x => x.GetParameters().Length)
                    .FirstOrDefault(x => x.GetParameters().FirstOrDefault()?.ParameterType.IsAssignableFrom(typeof(TArg)) == true);
                if (ctor != null)
                {
                    var pars = ctor.GetParameters();
                    var args = new object[pars.Length];
                    args[0] = arg;
                    for (int i = 1; i < pars.Length; i++) args[i] = _c.Resolve(pars[i].ParameterType);
                    var obj = (T)ctor.Invoke(args);
                    _c.InjectMembers(obj);
                    return obj;
                }
                var created = (T)_c.Construct(tType);
                // Try to inject into a matching settable property/field
                var assigned = false;
                foreach (var p in tType.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (p.CanWrite && p.PropertyType.IsAssignableFrom(typeof(TArg))) { p.SetValue(created, arg); assigned = true; break; }
                }
                if (!assigned)
                {
                    foreach (var f in tType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (f.FieldType.IsAssignableFrom(typeof(TArg))) { f.SetValue(created, arg); assigned = true; break; }
                    }
                }
                return created;
            }
        }
    }

    public sealed class SimplePool<T> : IObjectPool<T>, IDisposable
    {
        private readonly Func<T> _factory;
        private readonly Action<T> _onReturn;
        private readonly Action<T> _onRent;
        private readonly ConcurrentBag<T> _bag = new();
        private readonly int _capacity;
        public int Count => _bag.Count;

        public SimplePool(Func<T> factory, Action<T> onReturn = null, int capacity = 64, Action<T> onRent = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _onReturn = onReturn;
            _onRent = onRent;
            _capacity = Math.Max(1, capacity);
        }

        public T Get()
        {
            if (!_bag.TryTake(out var item)) item = _factory();
            _onRent?.Invoke(item); // on EVERY rent — undo whatever onReturn parked
            return item;
        }

        public void Return(T item)
        {
            _onReturn?.Invoke(item);
            if (_bag.Count < _capacity)
                _bag.Add(item);
            // else drop on the floor (GC will reclaim)
        }

        public void Dispose()
        {
            // If pooled items are IDisposable, try to dispose what we currently hold
            while (_bag.TryTake(out var item))
            {
                if (item is IDisposable d) d.Dispose();
            }
        }
    }
}

// ---------------- Example Usage ----------------
// var c = new ApanasikDI.Container()
//     .EnableFactorySupport()
//     .RegisterSingleton(new GameConfig())
//     .RegisterTransient<IEnemy, Goblin>()
//     .RegisterPooled<IBullet, Bullet>(initial: 16, capacity: 128);
//
// var enemy = c.Resolve<IEnemy>();
// using (var bullet = c.ResolvePooled<IBullet>())
// {
//     bullet.Value.Fire();
// }
//
// public class Player
// {
//     [ApanasikDI.Inject] private GameConfig _cfg; // field injection
//     public IEnemy Enemy { get; }
//     [ApanasikDI.Inject(Optional:true)] public ILogger Logger { get; set; } // property injection
//     [ApanasikDI.Inject]
//     public Player(IEnemy enemy) { Enemy = enemy; }
// }
