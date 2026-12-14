using System.Text.Json;
using Mangle.Ast;

namespace Mangle.Json2Struct;

/// <summary>Converts JSON values to Mangle constants (strings, floats, lists, structs).</summary>
public static class Json2Struct
{
    /// <summary>Converts a JSON object blob to a Mangle struct.</summary>
    public static Constant JsonToStruct(ReadOnlySpan<byte> jsonBlob)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(jsonBlob.ToArray());
        }
        catch (JsonException e)
        {
            throw new MangleException($"invalid JSON: {e.Message}", e);
        }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new MangleException($"expected a JSON object, got {doc.RootElement.ValueKind}");
            }
            return ConvertObject(doc.RootElement);
        }
    }

    /// <summary>Converts a JSON string to a Mangle struct.</summary>
    public static Constant JsonToStruct(string json) =>
        JsonToStruct(System.Text.Encoding.UTF8.GetBytes(json));

    /// <summary>Converts a JSON element to a Mangle value.</summary>
    public static Constant ConvertValue(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return Constant.String(value.GetString()!);
            case JsonValueKind.Number:
                return Constant.Float64(value.GetDouble());
            case JsonValueKind.True:
                return Constant.TrueConstant;
            case JsonValueKind.False:
                return Constant.FalseConstant;
            case JsonValueKind.Array:
            {
                Constant list = Constant.ListNil;
                List<JsonElement> items = value.EnumerateArray().ToList();
                for (int i = items.Count - 1; i >= 0; i--)
                {
                    list = Constant.ListCons(ConvertValue(items[i]), list);
                }
                return list;
            }
            case JsonValueKind.Object:
                return ConvertObject(value);
            default:
                throw new MangleException($"unexpected value {value.ValueKind}: {value}");
        }
    }

    private static Constant ConvertObject(JsonElement value)
    {
        var entries = new List<KeyValuePair<Constant, Constant>>();
        foreach (JsonProperty property in value.EnumerateObject())
        {
            Constant fieldName = Constant.Name("/" + property.Name);
            entries.Add(new KeyValuePair<Constant, Constant>(fieldName, ConvertValue(property.Value)));
        }
        return Constant.Struct(entries);
    }
}
