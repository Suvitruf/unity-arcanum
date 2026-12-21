using UnityEngine;

namespace ApanasikDI
{
    /// <summary>
    /// Factory for instantiating prefabs with automatic dependency injection.
    /// Inject this service instead of accessing the container directly.
    /// </summary>
    public class PrefabFactory
    {
        private readonly Container _container;

        public PrefabFactory(Container container)
        {
            _container = container;
        }

        /// <summary>
        /// Instantiates a prefab and injects all dependencies.
        /// </summary>
        public GameObject Instantiate(GameObject prefab, Transform parent = null)
        {
            GameObject instance = Object.Instantiate(prefab, parent);
            InjectIntoGameObject(instance);
            return instance;
        }

        /// <summary>
        /// Instantiates a prefab, injects dependencies, and returns a specific component.
        /// </summary>
        public T InstantiateAndGet<T>(GameObject prefab, Transform parent = null) where T : Component
        {
            GameObject instance = Instantiate(prefab, parent);
            return instance.GetComponent<T>();
        }

        /// <summary>
        /// Instantiates a prefab at a specific position and rotation with dependency injection.
        /// </summary>
        public GameObject Instantiate(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null)
        {
            GameObject instance = Object.Instantiate(prefab, position, rotation, parent);
            InjectIntoGameObject(instance);
            return instance;
        }

        /// <summary>
        /// Injects dependencies into all MonoBehaviours on a GameObject and its children.
        /// </summary>
        private void InjectIntoGameObject(GameObject gameObject)
        {
            // Get all MonoBehaviours including inactive ones and in children
            var components = gameObject.GetComponentsInChildren<MonoBehaviour>(true);

            foreach (var component in components)
            {
                if (component != null)
                {
                    _container.InjectInto(component);
                }
            }
        }
    }
}
