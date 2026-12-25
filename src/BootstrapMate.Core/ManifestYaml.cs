using System.Text.Json;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace BootstrapMate.Core;

/// <summary>Converts a YAML manifest to the JSON the processing pipeline reads.</summary>
public static class ManifestYaml
{
    /// <summary>
    /// The manifest fields that are booleans. Every other scalar stays a string,
    /// because the pipeline reads versions and arguments as strings.
    /// </summary>
    private static readonly HashSet<string> BooleanFields =
        new(StringComparer.Ordinal) { "baseline", "allowUnsigned", "ignoreChecksums" };

    public static string ToJson(string yamlContent)
    {
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .WithNodeDeserializer(new PlainBooleanDeserializer(), s => s.OnTop())
            .Build();

        var yamlObject = deserializer.Deserialize<object>(yamlContent);

        return JsonSerializer.Serialize(Resolve(yamlObject, field: null), new JsonSerializerOptions
        {
            WriteIndented = false
        });
    }

    private static object? Resolve(object? node, string? field) => node switch
    {
        PlainBoolean b => field is not null && BooleanFields.Contains(field) ? b.Value : b.Text,
        IDictionary<object, object> map => map.ToDictionary(
            pair => KeyText(pair.Key),
            pair => Resolve(pair.Value, KeyText(pair.Key))),
        IList<object> list => list.Select(item => Resolve(item, field: null)).ToList(),
        _ => node
    };

    private static string KeyText(object key) =>
        key is PlainBoolean b ? b.Text : key.ToString() ?? "";

    /// <summary>An unquoted true or false, with the text as it was written.</summary>
    private sealed record PlainBoolean(string Text, bool Value);

    private sealed class PlainBooleanDeserializer : INodeDeserializer
    {
        public bool Deserialize(IParser reader, Type expectedType,
            Func<IParser, Type, object?> nestedObjectDeserializer, out object? value,
            ObjectDeserializer rootDeserializer)
        {
            value = null;
            if (expectedType != typeof(object)
                || !reader.Accept<Scalar>(out var scalar)
                || scalar.Style != ScalarStyle.Plain
                || !scalar.Tag.IsEmpty
                || scalar.Value is not ("true" or "True" or "TRUE" or "false" or "False" or "FALSE"))
                return false;

            reader.MoveNext();
            value = new PlainBoolean(scalar.Value, bool.Parse(scalar.Value));
            return true;
        }
    }
}
