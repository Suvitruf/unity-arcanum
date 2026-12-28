using System;
using UnityEngine.Scripting;

namespace ApanasikDI
{
    /// <summary>
    /// Marks what the container fills in: a field, a property with a setter, or the constructor to use. A service that is not
    /// registered is an error, and the message names it. With <c>optional</c> the member keeps its value instead.
    /// </summary>
    /// <remarks>A <see cref="PreserveAttribute"/>, so that a build with code stripping keeps what only the container reaches.</remarks>
    [AttributeUsage(AttributeTargets.Constructor | AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Parameter)]
    public sealed class InjectAttribute : PreserveAttribute
    {
        public bool Optional { get; }

        public InjectAttribute(bool optional = false) => Optional = optional;
    }
}
