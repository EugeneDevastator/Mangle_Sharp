using System.Collections;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Mangle.Ast;

namespace Mangle.Proto2Struct;

/// <summary>Converts protocol buffer messages to Mangle structs via reflection.</summary>
public static class Proto2Struct
{
    /// <summary>
    /// Converts a message to a Mangle struct. Only populated fields are
    /// included, mirroring the protobuf runtime's field presence rules.
    /// </summary>
    public static Constant ProtoToStruct(IMessage msg)
    {
        var entries = new List<KeyValuePair<Constant, Constant>>();
        foreach (FieldDescriptor fd in msg.Descriptor.Fields.InFieldNumberOrder())
        {
            Constant fieldName;
            try
            {
                fieldName = Constant.Name("/" + fd.Name);
            }
            catch (MangleException e)
            {
                throw new MangleException($"Could not convert field name {fd.Name}: {e.Message}", e);
            }

            object? value = fd.Accessor.GetValue(msg);
            if (fd.IsMap)
            {
                if (value is not IDictionary map)
                {
                    throw new MangleException($"Could not convert map {fd.Name}: not a dictionary");
                }
                IList<FieldDescriptor> entryFields = fd.MessageType.Fields.InFieldNumberOrder();
                FieldDescriptor keyField = entryFields[0];
                FieldDescriptor valueField = entryFields[1];
                var mapEntries = new List<KeyValuePair<Constant, Constant>>();
                foreach (DictionaryEntry entry in map)
                {
                    Constant key = ProtoValueToConstant(keyField, entry.Key);
                    Constant mapValue = ProtoValueToConstant(valueField, entry.Value);
                    mapEntries.Add(new KeyValuePair<Constant, Constant>(key, mapValue));
                }
                entries.Add(new KeyValuePair<Constant, Constant>(fieldName, Constant.Map(mapEntries)));
                continue;
            }

            if (fd.IsRepeated)
            {
                if (value is not IEnumerable list)
                {
                    throw new MangleException($"Could not convert repeated field {fd.Name}: not a list");
                }
                var items = new List<Constant>();
                foreach (object? item in list)
                {
                    items.Add(ProtoValueToConstant(fd, item));
                }
                Constant l = Constant.ListNil;
                for (int i = items.Count - 1; i >= 0; i--)
                {
                    l = Constant.ListCons(items[i], l);
                }
                entries.Add(new KeyValuePair<Constant, Constant>(fieldName, l));
                continue;
            }

            if (!HasValue(fd, msg, value))
            {
                continue;
            }
            entries.Add(new KeyValuePair<Constant, Constant>(fieldName, ProtoValueToConstant(fd, value)));
        }
        return Constant.Struct(entries);
    }

    private static bool HasValue(FieldDescriptor fd, IMessage msg, object? value)
    {
        try
        {
            return fd.Accessor.HasValue(msg);
        }
        catch (InvalidOperationException)
        {
            // Proto3 implicit-presence scalar: present when non-default.
            return fd.FieldType switch
            {
                FieldType.Bool => (bool)value!,
                FieldType.String => ((string)value!).Length != 0,
                FieldType.Bytes => ((ByteString)value!).Length != 0,
                FieldType.Float => (float)value! != 0f,
                FieldType.Double => (double)value! != 0d,
                FieldType.Int32 or FieldType.SInt32 or FieldType.SFixed32 => Convert.ToInt32(value) != 0,
                FieldType.Int64 or FieldType.SInt64 or FieldType.SFixed64 => Convert.ToInt64(value) != 0,
                FieldType.UInt32 or FieldType.Fixed32 => Convert.ToUInt32(value) != 0,
                FieldType.UInt64 or FieldType.Fixed64 => Convert.ToUInt64(value) != 0,
                FieldType.Enum => Convert.ToInt64(value) != 0,
                FieldType.Message => value is not null,
                _ => value is not null,
            };
        }
    }

    /// <summary>Converts a proto field value to a Mangle constant.</summary>
    public static Constant ProtoValueToConstant(FieldDescriptor fd, object? value)
    {
        switch (fd.FieldType)
        {
            case FieldType.Bool:
                return (bool)value! ? Constant.TrueConstant : Constant.FalseConstant;
            case FieldType.SInt32:
            case FieldType.SInt64:
            case FieldType.Int32:
            case FieldType.Int64:
            case FieldType.SFixed32:
            case FieldType.SFixed64:
                return Constant.Number(Convert.ToInt64(value));
            case FieldType.UInt32:
            case FieldType.Fixed32:
                return Constant.Number(Convert.ToUInt32(value));
            case FieldType.UInt64:
            case FieldType.Fixed64:
                return Constant.Number(unchecked((long)Convert.ToUInt64(value)));
            case FieldType.Float:
            case FieldType.Double:
                return Constant.Float64(Convert.ToDouble(value));
            case FieldType.Bytes:
                return Constant.String(System.Text.Encoding.Latin1.GetString(((ByteString)value!).ToByteArray()));
            case FieldType.String:
                return Constant.String((string)value!);
            case FieldType.Message:
                return ProtoToStruct((IMessage)value!);
            case FieldType.Enum:
                return ProtoEnumToConstant(fd.EnumType, Convert.ToInt64(value));
            default:
                throw new MangleException($"proto field {fd.FullName} of unsupported kind: {fd.FieldType}");
        }
    }

    /// <summary>Converts a proto enum value to a Mangle name constant.</summary>
    public static Constant ProtoEnumToConstant(EnumDescriptor ed, long number)
    {
        EnumValueDescriptor? value = ed.FindValueByNumber((int)number);
        if (value is null)
        {
            throw new MangleException($"could not find enum value {number} in {ed.FullName}");
        }
        return Constant.Name("/" + ed.Name + "/" + value.Name);
    }
}
