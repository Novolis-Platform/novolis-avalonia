using System.Text.Json;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadCommandDtoJsonReader
{
    internal static CadCommandDto Parse(JsonElement root)
    {
        var cmd = new CadCommandDto();
        if (!TryResolveCommandObject(root, out var source))
            return cmd;

        ApplyStrings(source, cmd);
        ApplyGuids(source, cmd);
        ApplyFloats(source, cmd);
        ApplyBools(source, cmd);
        return cmd;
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

    static void ApplyStrings(JsonElement source, CadCommandDto cmd)
    {
        ApplyCoreStrings(source, cmd);
        ApplyExtendedStrings(source, cmd);
    }

    static void ApplyCoreStrings(JsonElement source, CadCommandDto cmd)
    {
        ApplyCoreIdentityStrings(source, cmd);
        ApplyCoreWorkspaceStrings(source, cmd);
    }

    static void ApplyCoreIdentityStrings(JsonElement source, CadCommandDto cmd)
    {
        if (TryString(source, "actionId", out var actionId))
            cmd.ActionId = actionId ?? "";
        if (TryString(source, "path", out var path))
            cmd.Path = path;
        if (TryString(source, "tool", out var tool))
            cmd.Tool = tool;
    }

    static void ApplyCoreWorkspaceStrings(JsonElement source, CadCommandDto cmd)
    {
        if (TryString(source, "viewMode", out var viewMode))
            cmd.ViewMode = viewMode;
        if (TryString(source, "workspace", out var workspace))
            cmd.Workspace = workspace;
        if (TryString(source, "selectionMode", out var selectionMode))
            cmd.SelectionMode = selectionMode;
    }

    static void ApplyExtendedStrings(JsonElement source, CadCommandDto cmd)
    {
        ApplyExtendedPromptStrings(source, cmd);
        ApplyExtendedOperationStrings(source, cmd);
    }

    static void ApplyExtendedPromptStrings(JsonElement source, CadCommandDto cmd)
    {
        if (TryString(source, "prompt", out var prompt))
            cmd.Prompt = prompt;
        if (TryString(source, "kind", out var kind))
            cmd.Kind = kind;
        if (TryString(source, "exportRoot", out var exportRoot))
            cmd.ExportRoot = exportRoot;
    }

    static void ApplyExtendedOperationStrings(JsonElement source, CadCommandDto cmd)
    {
        ApplyExtendedOperationPair(source, cmd);
        ApplyExtendedLinkStrings(source, cmd);
    }

    static void ApplyExtendedOperationPair(JsonElement source, CadCommandDto cmd)
    {
        if (TryString(source, "operation", out var operation))
            cmd.Operation = operation;
        if (TryString(source, "mode", out var mode))
            cmd.Mode = mode;
    }

    static void ApplyExtendedLinkStrings(JsonElement source, CadCommandDto cmd)
    {
        if (TryString(source, "linkMode", out var linkMode))
            cmd.LinkMode = linkMode;
        if (TryString(source, "realization", out var realization))
            cmd.Realization = realization;
    }

    static void ApplyGuids(JsonElement source, CadCommandDto cmd)
    {
        ApplyGuid(source, "entityId", value => cmd.EntityId = value);
        ApplyGuid(source, "targetId", value => cmd.TargetId = value);
        ApplyGuid(source, "cutterId", value => cmd.CutterId = value);
        ApplyGuid(source, "sourceId", value => cmd.SourceId = value);
    }

    static void ApplyGuid(JsonElement source, string name, Action<Guid> assign)
    {
        if (TryGuid(source, name, out var value))
            assign(value);
    }

    static void ApplyFloats(JsonElement source, CadCommandDto cmd)
    {
        if (TryFloat(source, "elevation", out var elevation))
            cmd.Elevation = elevation;
        if (TryFloat(source, "gridStep", out var grid))
            cmd.GridStep = grid;
        if (TryFloat(source, "tolerance", out var tol))
            cmd.Tolerance = tol;
    }

    static void ApplyBools(JsonElement source, CadCommandDto cmd)
    {
        if (TryBool(source, "snap", out var snap))
            cmd.Snap = snap;
        if (TryBool(source, "mergeAtPlane", out var merge))
            cmd.MergeAtPlane = merge;
    }

    static bool TryString(JsonElement el, string name, out string? value)
    {
        if (el.TryGetProperty(name, out var p))
        {
            value = p.GetString();
            return true;
        }

        value = null;
        return false;
    }

    static bool TryFloat(JsonElement el, string name, out float value)
    {
        if (el.TryGetProperty(name, out var p) && p.TryGetSingle(out value))
            return true;
        value = 0;
        return false;
    }

    static bool TryBool(JsonElement el, string name, out bool value)
    {
        if (el.TryGetProperty(name, out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = p.GetBoolean();
            return true;
        }

        value = false;
        return false;
    }

    static bool TryGuid(JsonElement el, string name, out Guid value)
    {
        if (el.TryGetProperty(name, out var p) && Guid.TryParse(p.GetString(), out value))
            return true;
        value = default;
        return false;
    }
}