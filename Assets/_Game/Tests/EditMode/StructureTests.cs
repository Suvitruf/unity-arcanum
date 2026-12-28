using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Arcanum.Runtime.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>
    /// The brake of <c>documentation_unity/services-and-scopes.md</c>: what ties the objects of the game together may become less, not more. When
    /// a test here fails, the way out is an injected service or an argument, not a higher limit. When a number has
    /// fallen, lower the limit with it.
    /// </summary>
    public sealed class StructureTests
    {
        private const int StaticVariables = 26;
        private const int WorldFields = 201;
        private const int WorldMembers = 865;

        private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Static | BindingFlags.Instance;

        private static IEnumerable<Type> GameTypes() => AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name.StartsWith("Arcanum.") && !assembly.GetName().Name.EndsWith(".Tests")
                && !assembly.GetName().Name.EndsWith(".Editor"))
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Namespace != null && type.Namespace.StartsWith("Arcanum")
                && !type.Name.StartsWith("<") && !type.Namespace.StartsWith("Arcanum.Runtime.Dev"));

        [Test]
        public void StaticVariablesDoNotGrow()
        {
            string[] found = GameTypes().SelectMany(type => type.GetFields(Declared)
                .Where(field => field.IsStatic && !field.IsLiteral && !field.IsInitOnly)
                .Select(field => $"{type.Name}.{Name(field)}")).OrderBy(name => name).ToArray();
            Assert.LessOrEqual(found.Length, StaticVariables, "static variables:\n" + string.Join("\n", found));
        }

        [Test]
        public void NobodyIsASingleton()
        {
            string[] found = GameTypes().Where(type => type.GetProperties(Declared).Any(property => IsStatic(property)
                    && !IsConstant(type, property) && property.PropertyType == type)
                || type.GetFields(Declared).Any(field => field.IsStatic && !field.IsInitOnly && field.FieldType == type && !type.IsEnum))
                .Select(type => type.Name).OrderBy(name => name).ToArray();
            Assert.IsEmpty(found, "an object everybody can reach: " + string.Join(", ", found));
        }

        // When scripts are compiled while something of theirs is open, the editor keeps the private fields of a component too, by
        // their name alone. It complains about the second one of a name ("The same field name is serialized multiple times").
        [Test]
        public void NoComponentRepeatsAFieldOfItsBase()
        {
            string[] found = GameTypes().Where(type => typeof(UnityEngine.Object).IsAssignableFrom(type))
                .SelectMany(type => Kept(type).Where(field => Bases(type).Any(parent => Kept(parent).Any(other => other.Name == field.Name)))
                    .Select(field => $"{type.Name}.{Name(field)}")).OrderBy(name => name).ToArray();
            Assert.IsEmpty(found, "fields that a base class has as well: " + string.Join(", ", found));
        }

        private static IEnumerable<FieldInfo> Kept(Type type)
            => type.GetFields(Declared).Where(field => !field.IsStatic && !field.IsInitOnly && !field.IsNotSerialized
                && (field.FieldType.IsSerializable || typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType)));

        private static IEnumerable<Type> Bases(Type type)
        {
            for (Type parent = type.BaseType; parent != null && parent.Namespace != null && parent.Namespace.StartsWith("Arcanum"); parent = parent.BaseType)
                yield return parent;
        }

        [Test]
        public void TheWorldDoesNotGrow()
        {
            Type world = typeof(ArcanumSectorDemo);
            int fields = world.GetFields(Declared).Count(field => !field.IsLiteral);
            // What only passes an interface on has a dot in its name. That is how the links get narrower.
            int members = world.GetMethods(Declared).Count(method => !method.IsSpecialName && !method.Name.StartsWith("<") && !method.Name.Contains("."));
            Assert.LessOrEqual(fields, WorldFields, "fields of ArcanumSectorDemo");
            Assert.LessOrEqual(members, WorldMembers, "methods of ArcanumSectorDemo");
        }

        private static bool IsStatic(PropertyInfo property) => (property.GetMethod ?? property.SetMethod).IsStatic;

        // A value without an owner, such as an empty one or the answers of a world that is not there.
        private static bool IsConstant(Type type, PropertyInfo property)
            => property.SetMethod == null && (type.IsValueType || property.GetMethod.GetCustomAttribute<CompilerGeneratedAttribute>() == null);

        // The variable behind an automatic property goes by the name of the property.
        private static string Name(FieldInfo field)
        {
            int end = field.Name.IndexOf(">k__BackingField", StringComparison.Ordinal);
            return end < 0 ? field.Name : field.Name.Substring(1, end - 1);
        }
    }
}
