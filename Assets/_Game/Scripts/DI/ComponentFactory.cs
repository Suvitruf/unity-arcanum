using UnityEngine;

namespace ApanasikDI
{
    /// <summary>
    /// Makes components and prefabs whose <see cref="InjectAttribute"/> members are filled in from one container. Every
    /// container has its own: whoever needs it asks for it like for any other service.
    /// </summary>
    public sealed class ComponentFactory
    {
        private readonly Container _container;

        internal ComponentFactory(Container container) => _container = container;

        /// <summary>AddComponent and injection in one. Unity runs <c>Awake</c> and <c>OnEnable</c> inside AddComponent when the
        /// object is active, that is before the injection: use the services from <c>Start</c> on, or in a method called after this.</summary>
        public T Add<T>(GameObject host) where T : Component
        {
            var made = host.AddComponent<T>();
            _container.InjectInto(made);
            return made;
        }

        /// <summary>A component on an object of its own. Here <c>Awake</c> already finds the services.</summary>
        public T Make<T>(string name, Transform parent = null) where T : Component
        {
            var host = new GameObject(name);
            host.SetActive(false);
            host.transform.SetParent(parent, false);
            T made = Add<T>(host);
            host.SetActive(true);
            return made;
        }

        /// <summary>Injects into all components of an object and its children, inactive ones too. A component that cannot be
        /// served is reported and does not keep the others from it.</summary>
        public void InjectInto(GameObject host)
        {
            foreach (MonoBehaviour component in host.GetComponentsInChildren<MonoBehaviour>(true))
                if (component) TryInjectInto(component); // a missing script is null here
        }

        /// <summary>Injects into a component that Unity made. What it needs and nobody registered is reported as an error.</summary>
        public void TryInjectInto(MonoBehaviour component)
        {
            try
            {
                _container.InjectInto(component);
            }
            catch (System.Exception e)
            {
                Debug.LogException(e, component);
            }
        }
    }
}
