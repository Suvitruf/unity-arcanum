using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ApanasikDI
{
    public interface IObjectPool<T> where T : class
    {
        /// <summary>Lends an object until the lease is disposed.</summary>
        Pooled<T> Rent();

        /// <summary>How many lie ready.</summary>
        int Count { get; }
    }

    /// <summary>An object on loan from a pool. Disposing gives it back, once: a second time, or through a copy of the lease,
    /// does nothing, so that nobody takes the object from whoever has it by then.</summary>
    public readonly struct Pooled<T> : IDisposable where T : class
    {
        private readonly ObjectPool<T> _pool;
        private readonly long _ticket;

        public T Value { get; }

        internal Pooled(ObjectPool<T> pool, T value, long ticket)
        {
            _pool = pool;
            _ticket = ticket;
            Value = value;
        }

        public void Dispose() => _pool?.Return(Value, _ticket);
    }

    /// <summary>
    /// Keeps objects that are costly to make for the next one who needs one. Of the main thread only.
    /// </summary>
    /// <remarks><c>onDiscard</c> takes what the pool does not keep: an object over its capacity, and all of them once the pool
    /// is disposed. Whatever is not collected with its last reference (a GameObject) has to be destroyed there.</remarks>
    public sealed class ObjectPool<T> : IObjectPool<T>, IDisposable where T : class
    {
        private readonly Func<T> _make;
        private readonly Action<T> _onRent;
        private readonly Action<T> _onReturn;
        private readonly Action<T> _onDiscard;
        private readonly Stack<T> _free = new();
        private readonly Dictionary<object, long> _lent = new(ByReference.Comparer);
        private readonly int _capacity;
        private long _lastTicket;
        private bool _isDisposed;

        public int Count => _free.Count;

        public ObjectPool(Func<T> make, int initial = 0, int capacity = 64, Action<T> onRent = null, Action<T> onReturn = null,
            Action<T> onDiscard = null)
        {
            _make = make ?? throw new ArgumentNullException(nameof(make));
            _capacity = Math.Max(1, capacity);
            _onRent = onRent;
            _onReturn = onReturn;
            _onDiscard = onDiscard;
            for (int i = 0; i < initial; i++) Park(_make());
        }

        public Pooled<T> Rent()
        {
            T item = _free.Count > 0 ? _free.Pop() : _make();
            _lent[item] = ++_lastTicket;
            _onRent?.Invoke(item); // for one that lay ready too: it undoes what onReturn did
            return new Pooled<T>(this, item, _lastTicket);
        }

        internal void Return(T item, long ticket)
        {
            if (!_lent.TryGetValue(item, out long current) || current != ticket) return;
            _lent.Remove(item);
            Park(item);
        }

        public void Dispose()
        {
            _isDisposed = true;
            while (_free.Count > 0) Discard(_free.Pop());
        }

        private void Park(T item)
        {
            _onReturn?.Invoke(item);
            if (!_isDisposed && _free.Count < _capacity) _free.Push(item);
            else Discard(item); // over the capacity, or a lease that outlived the pool
        }

        private void Discard(T item)
        {
            _onDiscard?.Invoke(item);
            if (item is IDisposable disposable) disposable.Dispose();
        }
    }

    /// <summary>Compares by identity: a destroyed Unity object equals null, and every other destroyed one.</summary>
    internal sealed class ByReference : IEqualityComparer<object>
    {
        public static readonly ByReference Comparer = new();

        bool IEqualityComparer<object>.Equals(object one, object other) => ReferenceEquals(one, other);

        int IEqualityComparer<object>.GetHashCode(object item) => RuntimeHelpers.GetHashCode(item);
    }
}
