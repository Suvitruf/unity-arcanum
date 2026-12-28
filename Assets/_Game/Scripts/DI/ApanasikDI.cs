using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ApanasikDI
{
    public enum ServiceLifetime
    {
        /// <summary>One for the container it is registered in, and for the scopes inside it.</summary>
        Singleton,

        /// <summary>A new one for everybody who asks. Whoever asked also disposes it.</summary>
        Transient,
    }

    public interface IContainer : IDisposable
    {
        T Resolve<T>();
        object Resolve(Type type);

        /// <summary>False when the type is registered neither here nor further out. What goes wrong while a registered one is
        /// made is thrown: a fault in a constructor must not look like a missing registration.</summary>
        bool TryResolve<T>(out T value);

        /// <summary>Every registration of a type, from the outermost container inwards.</summary>
        IReadOnlyList<T> ResolveAll<T>();

        /// <summary>Borrows an object from the pool of its type. Disposing the lease gives it back.</summary>
        Pooled<T> ResolvePooled<T>() where T : class;

        /// <summary>Makes an object of a class that need not be registered, with what its constructor and its
        /// <see cref="InjectAttribute"/> members ask for. The caller owns it.</summary>
        T Create<T>();
    }

    public interface IFactory<T>
    {
        T Create();
    }

    public interface IFactory<TArg, T>
    {
        T Create(TArg arg);
    }

    /// <summary>
    /// Holds the services of one lifetime and hands them out. A scope (<see cref="CreateScope"/>) is a container inside
    /// another one: it asks further out for what it does not have itself, and is thrown away as a whole with all it made.
    /// </summary>
    /// <remarks>
    /// Nothing is made up: a class that nobody registered is an error with its name, never a second private instance of it.
    /// <see cref="Dispose"/> takes the scopes inside first, then what this container made, the last one first. What was handed
    /// over ready made stays with whoever made it. Of the main thread only.
    /// </remarks>
    public sealed class Container : IContainer
    {
        private sealed class Registration
        {
            public readonly Container Owner;
            public readonly Type Service;
            public readonly ServiceLifetime Lifetime;
            public readonly Func<Container, object> Make; // null: handed over ready made
            public object Instance;

            public Registration(Container owner, Type service, ServiceLifetime lifetime, Func<Container, object> make, object instance = null)
            {
                Owner = owner;
                Service = service;
                Lifetime = lifetime;
                Make = make;
                Instance = instance;
            }
        }

        /// <summary>The members of a type that carry <see cref="InjectAttribute"/>, base classes included. Looked up once for each
        /// type; they say nothing about a container and so are shared by all.</summary>
        private sealed class InjectionPlan
        {
            private static readonly ConcurrentDictionary<Type, InjectionPlan> Plans = new();

            public readonly List<(FieldInfo Field, bool Optional)> Fields = new();
            public readonly List<(PropertyInfo Property, bool Optional)> Properties = new();
            public bool IsEmpty => Fields.Count == 0 && Properties.Count == 0;

            public static InjectionPlan Of(Type type) => Plans.GetOrAdd(type, t => new InjectionPlan(t));

            private InjectionPlan(Type type)
            {
                // Class by class: GetFields of the type itself leaves out the private fields of its base classes.
                const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                for (Type t = type; t != null && t != typeof(object) && t != typeof(MonoBehaviour); t = t.BaseType)
                {
                    foreach (FieldInfo field in t.GetFields(Declared))
                        if (field.GetCustomAttribute<InjectAttribute>() is { } mark) Fields.Add((field, mark.Optional));
                    foreach (PropertyInfo property in t.GetProperties(Declared))
                        if (property.CanWrite && property.GetCustomAttribute<InjectAttribute>() is { } mark) Properties.Add((property, mark.Optional));
                }
            }
        }

        private readonly string _name;
        private readonly Container _parent;
        private readonly List<Container> _scopes = new();
        private readonly Dictionary<Type, List<Registration>> _registrations = new();
        private readonly Dictionary<Type, Func<Container, Type[], object>> _openGenerics = new();
        private readonly List<IDisposable> _made = new();       // in the order they were made
        private readonly List<(object Key, Type Type)> _making; // what waits for its dependencies now, of all scopes together

        // Weak: a component that is destroyed must not be kept by the container that served it. By identity: the == of a Unity
        // object asks the engine.
        private readonly ConditionalWeakTable<object, object> _injected = new();
        private bool _isDisposed;

        public Container(string name = "application") : this(name, null)
        {
        }

        private Container(string name, Container parent)
        {
            _name = name;
            _parent = parent;
            _making = parent?._making ?? new List<(object, Type)>();
            RegisterSingleton(new ComponentFactory(this));
        }

        public override string ToString() => _parent == null ? _name : $"{_parent}/{_name}";

        /// <summary>A container inside this one. It lives no longer than this one.</summary>
        public Container CreateScope(string name)
        {
            ThrowIfDisposed();
            var scope = new Container(name, this);
            _scopes.Add(scope);
            return scope;
        }

        // -------- Registration. The last one of a type wins, and one in a scope hides those further out. --------

        /// <summary>A service that exists already. It is not disposed here: whoever made it does that.</summary>
        public Container RegisterSingleton<TService>(TService instance) => RegisterSingleton(typeof(TService), instance);

        /// <inheritdoc cref="RegisterSingleton{TService}(TService)"/>
        public Container RegisterSingleton(Type service, object instance)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance), $"No {service.Name} was handed over.");
            return Add(new Registration(this, service, ServiceLifetime.Singleton, null, instance));
        }

        /// <summary>A service that is made when it is first asked for, and disposed with this container.</summary>
        public Container RegisterSingleton<TService>(Func<IContainer, TService> make)
            => Add(new Registration(this, typeof(TService), ServiceLifetime.Singleton, c => make(c)));

        /// <inheritdoc cref="RegisterSingleton{TService}(Func{IContainer, TService})"/>
        public Container RegisterSingleton<TService, TImplementation>() where TImplementation : TService
            => Add(new Registration(this, typeof(TService), ServiceLifetime.Singleton, c => c.Construct(typeof(TImplementation))));

        /// <summary>Everybody gets a new one, with the services of the container they ask.</summary>
        public Container RegisterTransient<TService>(Func<IContainer, TService> make)
            => Add(new Registration(this, typeof(TService), ServiceLifetime.Transient, c => make(c)));

        /// <inheritdoc cref="RegisterTransient{TService}(Func{IContainer, TService})"/>
        public Container RegisterTransient<TService, TImplementation>() where TImplementation : TService
            => Add(new Registration(this, typeof(TService), ServiceLifetime.Transient, c => c.Construct(typeof(TImplementation))));

        /// <summary>A pool, to be asked for as <see cref="IObjectPool{T}"/>. See <see cref="ObjectPool{T}"/> for the hooks.</summary>
        public Container RegisterPooled<T>(Func<IContainer, T> make, int initial = 0, int capacity = 64,
            Action<T> onRent = null, Action<T> onReturn = null, Action<T> onDiscard = null) where T : class
            => RegisterSingleton<IObjectPool<T>>(c => new ObjectPool<T>(() => make(c), initial, capacity, onRent, onReturn, onDiscard));

        /// <summary>Lets <see cref="IFactory{T}"/> and <see cref="IFactory{TArg, T}"/> be asked for without a registration of each.</summary>
        public Container EnableFactorySupport()
        {
            _openGenerics[typeof(IFactory<>)] = (c, types) => Activator.CreateInstance(typeof(Factory<>).MakeGenericType(types), c);
            _openGenerics[typeof(IFactory<,>)] = (c, types) => Activator.CreateInstance(typeof(Factory<,>).MakeGenericType(types), c);
            return this;
        }

        private Container Add(Registration registration)
        {
            ThrowIfDisposed();
            if (!_registrations.TryGetValue(registration.Service, out List<Registration> list))
                _registrations[registration.Service] = list = new List<Registration>();
            list.Add(registration);
            return this;
        }

        // -------- Resolving --------

        public T Resolve<T>() => (T)Resolve(typeof(T));

        public object Resolve(Type type)
        {
            ThrowIfDisposed();
            for (Container c = this; c != null; c = c._parent)
            {
                if (c._registrations.TryGetValue(type, out List<Registration> list)) return Get(list[^1]);
                if (type.IsGenericType && c._openGenerics.TryGetValue(type.GetGenericTypeDefinition(), out Func<Container, Type[], object> make))
                    return make(this, type.GetGenericArguments());
            }

            throw new InvalidOperationException($"{type.Name} is not registered in '{this}'.{Chain()}");
        }

        public bool TryResolve<T>(out T value)
        {
            bool isRegistered = IsRegistered(typeof(T));
            value = isRegistered ? Resolve<T>() : default;
            return isRegistered;
        }

        public IReadOnlyList<T> ResolveAll<T>()
        {
            ThrowIfDisposed();
            var all = new List<T>();
            if (_parent != null) all.AddRange(_parent.ResolveAll<T>());
            if (!_registrations.TryGetValue(typeof(T), out List<Registration> list)) return all;
            foreach (Registration registration in list) all.Add((T)Get(registration));
            return all;
        }

        public Pooled<T> ResolvePooled<T>() where T : class => Resolve<IObjectPool<T>>().Rent();

        public T Create<T>()
        {
            ThrowIfDisposed();
            object made = Guarded(typeof(T), typeof(T), c => c.Construct(typeof(T)));
            InjectInto(made);
            return (T)made;
        }

        private bool IsRegistered(Type type)
        {
            for (Container c = this; c != null; c = c._parent)
                if (c._registrations.ContainsKey(type) || (type.IsGenericType && c._openGenerics.ContainsKey(type.GetGenericTypeDefinition()))) return true;
            return false;
        }

        // A singleton belongs to where it is registered and sees only what is there and further out: it lives longer than the
        // scope that happens to ask first.
        private object Get(Registration registration)
        {
            if (registration.Lifetime == ServiceLifetime.Transient)
            {
                object made = Guarded(registration, registration.Service, registration.Make);
                InjectInto(made);
                return made;
            }

            Container owner = registration.Owner;
            if (registration.Instance == null)
            {
                object made = owner.Guarded(registration, registration.Service, registration.Make);
                registration.Instance = made ?? throw new InvalidOperationException($"The registration of {registration.Service.Name} gave nothing.");
                if (made is IDisposable disposable) owner._made.Add(disposable);
            }

            owner.InjectInto(registration.Instance); // after it is known here: two services may name each other in their members
            return registration.Instance;
        }

        // Two services that ask for each other in their constructors would go round for ever.
        private object Guarded(object key, Type type, Func<Container, object> make)
        {
            foreach ((object waiting, _) in _making)
                if (Equals(waiting, key)) throw new InvalidOperationException($"{type.Name} needs itself.{Chain()} > {type.Name}");
            _making.Add((key, type));
            try
            {
                return make(this);
            }
            finally
            {
                _making.RemoveAt(_making.Count - 1);
            }
        }

        private string Chain() => _making.Count == 0 ? "" : " Asked for by " + string.Join(" > ", _making.Select(m => m.Type.Name));

        // -------- Making and injecting --------

        private object Construct(Type type)
        {
            MethodInfo baked = type.GetMethod("__ApanasikDI_BakedCreate", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Container) }, null);
            if (baked != null) return baked.Invoke(null, new object[] { this });

            ConstructorInfo[] constructors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            ConstructorInfo chosen = Array.Find(constructors, c => c.IsDefined(typeof(InjectAttribute)));
            if (chosen == null)
            {
                Array.Sort(constructors, (one, other) => other.GetParameters().Length.CompareTo(one.GetParameters().Length));
                chosen = Array.Find(constructors, c => Array.TrueForAll(c.GetParameters(), p => IsOptional(p) || IsRegistered(p.ParameterType)));
            }

            // Without one that can be served the longest is tried, and the message names what it lacks.
            chosen ??= constructors.FirstOrDefault() ?? throw new InvalidOperationException($"{type.Name} has no constructor.");
            try
            {
                return chosen.Invoke(Array.ConvertAll(chosen.GetParameters(), Argument));
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        private static bool IsOptional(ParameterInfo parameter)
            => parameter.HasDefaultValue || parameter.GetCustomAttribute<InjectAttribute>()?.Optional == true;

        private object Argument(ParameterInfo parameter)
        {
            if (!IsOptional(parameter) || IsRegistered(parameter.ParameterType)) return Resolve(parameter.ParameterType);
            if (parameter.HasDefaultValue) return parameter.DefaultValue;
            return parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null;
        }

        /// <summary>Fills in the <see cref="InjectAttribute"/> members of an object, once. One that cannot be served does not keep
        /// the others from it; the exception at the end names them all.</summary>
        public void InjectInto(object target)
        {
            ThrowIfDisposed();
            if (target == null) return;
            InjectionPlan plan = InjectionPlan.Of(target.GetType());
            if (plan.IsEmpty || _injected.TryGetValue(target, out _)) return;
            _injected.Add(target, null);

            List<Exception> faults = null;
            foreach ((FieldInfo field, bool optional) in plan.Fields)
                if (TryServe(field, field.FieldType, optional, ref faults, out object value)) field.SetValue(target, value);
            foreach ((PropertyInfo property, bool optional) in plan.Properties)
                if (TryServe(property, property.PropertyType, optional, ref faults, out object value)) property.SetValue(target, value);
            if (faults == null) return;
            throw new InvalidOperationException($"{target.GetType().Name} was not served in full: {string.Join(" ", faults.Select(f => f.Message))}", faults[0]);
        }

        private bool TryServe(MemberInfo member, Type type, bool optional, ref List<Exception> faults, out object value)
        {
            value = null;
            if (optional && !IsRegistered(type)) return false;
            try
            {
                value = Resolve(type);
                return true;
            }
            catch (Exception e)
            {
                (faults ??= new List<Exception>()).Add(new InvalidOperationException($"{member.DeclaringType?.Name}.{member.Name}: {e.Message}", e));
                return false;
            }
        }

        // -------- The end --------

        public void Dispose()
        {
            if (_isDisposed) return;
            while (_scopes.Count > 0) _scopes[^1].Dispose(); // takes itself off the list
            _isDisposed = true;
            _parent?._scopes.Remove(this);
            for (int i = _made.Count - 1; i >= 0; i--)
            {
                try
                {
                    _made[i].Dispose();
                }
                catch (Exception e)
                {
                    Debug.LogException(e); // the others are still to go
                }
            }

            _made.Clear();
            _registrations.Clear();
            _openGenerics.Clear();
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed) throw new ObjectDisposedException(ToString());
        }

        private sealed class Factory<T> : IFactory<T>
        {
            private readonly Container _container;
            public Factory(Container container) => _container = container;
            public T Create() => _container.IsRegistered(typeof(T)) ? _container.Resolve<T>() : _container.Create<T>();
        }

        /// <summary>The argument goes to the first parameter of the longest constructor that takes it there. Without one it goes to
        /// the first property or field of its type.</summary>
        private sealed class Factory<TArg, T> : IFactory<TArg, T>
        {
            private readonly Container _container;
            public Factory(Container container) => _container = container;

            public T Create(TArg arg)
            {
                ConstructorInfo constructor = typeof(T).GetConstructors().OrderByDescending(c => c.GetParameters().Length)
                    .FirstOrDefault(c => c.GetParameters().FirstOrDefault()?.ParameterType.IsAssignableFrom(typeof(TArg)) == true);
                if (constructor != null)
                {
                    ParameterInfo[] parameters = constructor.GetParameters();
                    var arguments = new object[parameters.Length];
                    arguments[0] = arg;
                    for (int i = 1; i < parameters.Length; i++) arguments[i] = _container.Argument(parameters[i]);
                    var made = (T)constructor.Invoke(arguments);
                    _container.InjectInto(made);
                    return made;
                }

                const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var created = _container.Create<T>();
                PropertyInfo property = typeof(T).GetProperties(All).FirstOrDefault(p => p.CanWrite && p.PropertyType.IsAssignableFrom(typeof(TArg)));
                if (property != null) property.SetValue(created, arg);
                else typeof(T).GetFields(All).FirstOrDefault(f => f.FieldType.IsAssignableFrom(typeof(TArg)))?.SetValue(created, arg);
                return created;
            }
        }
    }
}
