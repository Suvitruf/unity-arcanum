using System.Linq;
using System.Reflection;
using Arcanum.Runtime.UI;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public class BaseWindowTests
    {
        // Unity calls the message of the most derived class alone. A window with an Update of its own loses
        // Esc, one with an OnDestroy of its own leaves the gameplay keys muted: BaseWindow has hooks for both.
        [TestCase("Awake")]
        [TestCase("Update")]
        [TestCase("OnDestroy")]
        public void NoWindowHidesAMessageOfTheBase(string message)
        {
            const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            Assert.IsNotNull(typeof(BaseWindow).GetMethod(message, Declared));
            string[] hiding = typeof(BaseWindow).Assembly.GetTypes()
                .Where(type => type.IsSubclassOf(typeof(BaseWindow)) && type.GetMethod(message, Declared) != null)
                .Select(type => type.Name).ToArray();
            CollectionAssert.IsEmpty(hiding);
        }
    }
}
