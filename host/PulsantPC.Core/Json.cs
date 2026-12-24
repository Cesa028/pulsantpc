using System.Text.Json;

namespace PulsantPC.Core;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

public sealed class ProtocolException(string message) : Exception(message);

/// <summary>Lettura severa dei campi ricevuti dal telefono: ogni valore fuori forma è un errore.</summary>
public readonly struct Message(JsonElement root)
{
    public string Type => Text("t", 40);

    public static Message Parse(ReadOnlyMemory<byte> data)
    {
        try
        {
            using var document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 4 });
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ProtocolException("Oggetto atteso");
            return new Message(document.RootElement.Clone());
        }
        catch (JsonException)
        {
            throw new ProtocolException("JSON non valido");
        }
    }

    public string Text(string name, int maxLength)
    {
        if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString()!;
            if (text.Length > 0 && text.Length <= maxLength) return text;
        }
        throw new ProtocolException($"Campo '{name}' non valido");
    }

    public byte[] Bytes(string name, int maxLength)
    {
        var text = Text(name, maxLength * 4 / 3 + 4);
        try
        {
            var data = Convert.FromBase64String(text);
            if (data.Length <= maxLength) return data;
        }
        catch (FormatException) { }
        throw new ProtocolException($"Campo '{name}' non valido");
    }

    public float Fraction(string name)
    {
        if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetSingle(out var number) && number is >= 0 and <= 1) return number;
        throw new ProtocolException($"Campo '{name}' non valido");
    }

    public bool Flag(string name)
    {
        if (root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return value.GetBoolean();
        throw new ProtocolException($"Campo '{name}' non valido");
    }
}
