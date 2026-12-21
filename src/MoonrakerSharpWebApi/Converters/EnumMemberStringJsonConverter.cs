using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AndreasReitberger.API.Moonraker.Converters
{
    public sealed class EnumMemberStringJsonConverter<TEnum> : JsonConverter<TEnum>
        where TEnum : struct, System.Enum
    {
        private static readonly Dictionary<string, TEnum> StringToEnum = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<TEnum, string> EnumToString = [];

        static EnumMemberStringJsonConverter()
        {
            foreach (FieldInfo field in typeof(TEnum).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                TEnum value = (TEnum)field.GetValue(null)!;
                string wireName = field.GetCustomAttribute<EnumMemberAttribute>()?.Value ?? field.Name;
                StringToEnum[wireName] = value;
                StringToEnum[field.Name] = value;
                EnumToString[value] = wireName;
            }
        }

        public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                string? value = reader.GetString();
                if (value is not null && StringToEnum.TryGetValue(value, out TEnum enumValue))
                    return enumValue;
                if (value is not null && System.Enum.TryParse(value, ignoreCase: true, out enumValue))
                    return enumValue;
            }
            else if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out long numericValue))
            {
                return (TEnum)System.Enum.ToObject(typeof(TEnum), numericValue);
            }

            throw new JsonException($"Unable to convert the JSON token to {typeof(TEnum).Name}.");
        }

        public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
        {
            if (!EnumToString.TryGetValue(value, out string? wireName))
            {
                writer.WriteNumberValue(Convert.ToInt64(value));
                return;
            }
            writer.WriteStringValue(wireName);
        }
    }
}
