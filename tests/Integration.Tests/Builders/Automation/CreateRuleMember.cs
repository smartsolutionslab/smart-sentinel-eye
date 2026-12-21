using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.Automation;

/// <summary>An optional member of <c>POST /rules</c> that is absent, or written as a value or as <c>null</c>.</summary>
[JsonConverter(typeof(CreateRuleMemberConverter))]
internal readonly record struct CreateRuleMember<T>(bool IsWritten, T Value)
{
    public static CreateRuleMember<T> Written(T value) => new(true, value);
}

internal sealed class CreateRuleMemberConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(CreateRuleMember<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert.GenericTypeArguments[0]))!;

    private sealed class Converter<T> : JsonConverter<CreateRuleMember<T>>
    {
        public override CreateRuleMember<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            CreateRuleMember<T>.Written(JsonSerializer.Deserialize<T>(ref reader, options)!);

        public override void Write(Utf8JsonWriter writer, CreateRuleMember<T> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.Value, options);
    }
}
