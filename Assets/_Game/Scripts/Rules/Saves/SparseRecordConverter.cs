using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;

namespace Arcanum.Runtime.Saves
{
    /// <summary>A value an object may be without: null says that it has none. Any other value of a record is always
    /// there, and null says that an older save does not know it.</summary>
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class MayBeNoneAttribute : Attribute
    {
    }

    /// <summary>Writes the public fields of a record without its zeros, which nearly half the values of an item are. It
    /// names the values it does not know instead, those an older save left out: they stand for the prototype's. A
    /// record without that list is of such a save, and there no missing value is known.</summary>
    internal sealed class SparseRecordConverter<T> : JsonConverter<T> where T : class, new()
    {
        private const string Unknown = "Unknown";
        private static readonly Dictionary<string, Field> Fields = FieldsOf(typeof(T));

        public override T ReadJson(JsonReader reader, Type type, T existing, bool hasExisting, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            var record = new T();
            var zeros = new HashSet<string>(Fields.Keys);
            List<string> unknown = null;
            while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
            {
                string name = (string)reader.Value;
                reader.Read();
                if (name == Unknown) unknown = serializer.Deserialize<List<string>>(reader);
                else if (Fields.TryGetValue(name, out Field field))
                {
                    field.Info.SetValue(record, serializer.Deserialize(reader, field.Info.FieldType));
                    zeros.Remove(name);
                }
                else reader.Skip();
            }

            if (unknown == null) return record;
            zeros.ExceptWith(unknown);
            foreach (string name in zeros)
                if (Fields[name].Zero != null) Fields[name].Info.SetValue(record, Fields[name].NewZero());
            return record;
        }

        public override void WriteJson(JsonWriter writer, T record, JsonSerializer serializer)
        {
            var unknown = new List<string>();
            writer.WriteStartObject();
            foreach (Field field in Fields.Values)
            {
                object value = field.Info.GetValue(record);
                if (value == null && field.Zero != null) unknown.Add(field.Info.Name);
                if (value == null || field.IsZero(value)) continue;
                writer.WritePropertyName(field.Info.Name);
                serializer.Serialize(writer, value);
            }

            writer.WritePropertyName(Unknown);
            serializer.Serialize(writer, unknown);
            writer.WriteEndObject();
        }

        /// <summary>Takes from another record whatever this one says nothing of.</summary>
        public static void FillMissing(T record, T source)
        {
            foreach (Field field in Fields.Values)
                if (field.Info.GetValue(record) == null) field.Info.SetValue(record, field.Info.GetValue(source));
        }

        private static Dictionary<string, Field> FieldsOf(Type type)
        {
            var fields = new Dictionary<string, Field>();
            foreach (FieldInfo info in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                fields.Add(info.Name, new Field(info));
            return fields;
        }

        private readonly struct Field
        {
            public readonly FieldInfo Info;
            public readonly object Zero; // null: when the field is missing the object has none of it

            public Field(FieldInfo info)
            {
                Info = info;
                Type type = Nullable.GetUnderlyingType(info.FieldType) ?? info.FieldType;
                bool isCounted = type.IsPrimitive || typeof(IDictionary).IsAssignableFrom(type);
                Zero = isCounted && !info.IsDefined(typeof(MayBeNoneAttribute), false) ? Activator.CreateInstance(type) : null;
            }

            public bool IsZero(object value) => value is IDictionary entries ? Zero != null && entries.Count == 0 : value.Equals(Zero);

            public object NewZero() => Zero is IDictionary ? Activator.CreateInstance(Zero.GetType()) : Zero;
        }
    }
}
