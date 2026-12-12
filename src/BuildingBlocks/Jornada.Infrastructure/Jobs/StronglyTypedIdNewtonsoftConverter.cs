using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Jornada.SharedKernel;
using Newtonsoft.Json;

namespace Jornada.Infrastructure.Jobs;

/// <summary>
/// Serializes the strongly typed ids (<see cref="TenantId"/>, <see cref="EmployeeId"/>…) of the arguments of a Hangfire job as their canonical UUID text, the
/// same shape as <c>StronglyTypedIdJsonConverter</c> gives them in System.Text.Json: Hangfire stores the arguments with Newtonsoft.Json.
/// </summary>
internal sealed class StronglyTypedIdNewtonsoftConverter : JsonConverter
{
    private static readonly ConcurrentDictionary<Type, (PropertyInfo Value, MethodInfo Parse)?> Shapes = new();

    public override bool CanConvert(Type objectType) => ShapeOf(Nullable.GetUnderlyingType(objectType) ?? objectType) is not null;

    public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is null)
        {
            writer.WriteNull();
            return;
        }

        var shape = ShapeOf(value.GetType()) ?? throw new JsonSerializationException("Not a strongly typed id.");
        writer.WriteValue(((Guid)shape.Value.GetValue(value)!).ToString("D"));
    }

    public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (reader.TokenType == JsonToken.Null)
        {
            return null;
        }

        var type = Nullable.GetUnderlyingType(objectType) ?? objectType;
        var shape = ShapeOf(type) ?? throw new JsonSerializationException("Not a strongly typed id.");
        var text = reader.Value as string ?? throw new JsonSerializationException("A strongly typed id is a UUID string.");
        try
        {
            return shape.Parse.Invoke(null, [text, CultureInfo.InvariantCulture]);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is FormatException format)
        {
            throw new JsonSerializationException("A strongly typed id is not a valid UUID.", format);
        }
    }

    private static (PropertyInfo Value, MethodInfo Parse)? ShapeOf(Type type) => Shapes.GetOrAdd(type, static t =>
    {
        var isId = t.IsValueType && t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IStronglyTypedId<>) && i.GenericTypeArguments[0] == t);
        if (!isId)
        {
            return null;
        }

        var value = t.GetProperty(nameof(TenantId.Value), BindingFlags.Public | BindingFlags.Instance);
        var parse = t.GetMethod(nameof(TenantId.Parse), BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(IFormatProvider)]);
        return value is not null && parse is not null ? (value, parse) : null;
    });
}
