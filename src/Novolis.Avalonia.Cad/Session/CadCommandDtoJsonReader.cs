using System.Text.Json;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadCommandDtoJsonReader
{
    internal static CadCommandDto Parse(JsonElement root)
    {
        if (!TryResolveCommandObject(root, out var source))
            return new CadCommandDto();

        return JsonSerializer.Deserialize<CadCommandDto>(source.GetRawText(), CadSessionJsonDispatcher.JsonOptions)
            ?? new CadCommandDto();
    }

    static bool TryResolveCommandObject(JsonElement root, out JsonElement source)
    {
        source = default;
        if (root.ValueKind != JsonValueKind.Object)
            return false;

        if (root.TryGetProperty("command", out var nested) || root.TryGetProperty("args", out nested))
            source = nested;
        else
            source = root;

        return source.ValueKind == JsonValueKind.Object;
    }
}
