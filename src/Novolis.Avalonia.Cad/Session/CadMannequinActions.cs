using System.Globalization;
using System.Numerics;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadMannequinActions
{
    public static CadCommandResultDto Add(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var pose = ParsePose(Prop(command, "pose") ?? command.Mode);
        var height = PropFloat(command, "height", CadMannequin.DefaultHeightMeters);
        var ground = command.Center is { Length: >= 3 } ? CadVec.To(command.Center) : Vector3.Zero;
        var yaw = PropFloat(command, "yaw", 0f);
        var figure = CadMannequinAuthoring.Add(document.Document, Prop(command, "name"), pose, height, ground, yaw);
        if (Prop(command, "express") is { } express)
            ApplyExpression(figure, express);
        bus.Execute(new AddEntityCommand(figure));
        document.SelectedId = figure.Id;
        return Ok(CadSessionActionIds.AddMannequin, $"Mannequin {figure.Name}", [figure.Id.ToString()]);
    }

    public static CadCommandResultDto Pose(CadDocumentSession document, CadCommandDto command)
    {
        var figure = Resolve(document, command);
        if (figure is null)
            return Fail(CadSessionActionIds.PoseMannequin, "Select a mannequin.", "noSelection");
        var pose = ParsePose(Prop(command, "pose") ?? command.Mode ?? "stand");
        CadMannequinAuthoring.ApplyPose(figure, pose);
        if (Prop(command, "express") is { } express)
            ApplyExpression(figure, express);
        return Ok(CadSessionActionIds.PoseMannequin, $"Pose {figure.Name} {figure.Mode}", [figure.Id.ToString()]);
    }

    public static CadCommandResultDto Rig(CadDocumentSession document, CadCommandDto command)
    {
        var figure = Resolve(document, command);
        if (figure is null)
            return Fail(CadSessionActionIds.RigMannequin, "Select a mannequin.", "noSelection");
        var express = Prop(command, "express") ?? command.Prompt;
        if (string.IsNullOrWhiteSpace(express))
            return Fail(CadSessionActionIds.RigMannequin, "Rig needs an express string.", "badArgs");
        ApplyExpression(figure, express);
        return Ok(CadSessionActionIds.RigMannequin, $"Rig {figure.Name}", [figure.Id.ToString()]);
    }

    private static CadEntity? Resolve(CadDocumentSession document, CadCommandDto command)
    {
        var id = command.EntityId ?? command.TargetId ?? document.SelectedId;
        if (id is { } selected)
        {
            var entity = document.Document.Entities.FirstOrDefault(e => e.Id == selected);
            if (entity is not null && entity.IsMannequin())
                return entity;
        }

        var name = Prop(command, "name");
        if (!string.IsNullOrWhiteSpace(name))
            return document.Document.Entities.FirstOrDefault(e =>
                e.IsMannequin() && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

        return document.Document.Entities.LastOrDefault(e => e.IsMannequin());
    }

    private static void ApplyExpression(CadEntity figure, string expression)
    {
        foreach (var raw in expression.Split([';', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (CadMannequinPoseNames.TryParse(raw, out var pose))
            {
                CadMannequinAuthoring.ApplyPose(figure, pose);
                continue;
            }

            var eq = raw.IndexOf('=');
            if (eq <= 0)
                throw new ArgumentException($"Unknown mannequin expression '{raw}'.");
            var key = raw[..eq].Trim();
            if (!CadMannequinJointNames.TryParse(key, out var joint))
                throw new ArgumentException($"Unknown mannequin joint '{key}'.");
            if (!float.TryParse(raw[(eq + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var degrees))
                throw new ArgumentException($"Joint '{key}' needs a numeric angle.");
            CadMannequinAuthoring.SetJoint(figure, joint, degrees);
        }
    }

    private static CadMannequinPose ParsePose(string? value) =>
        CadMannequinPoseNames.TryParse(value, out var pose) ? pose : CadMannequinPose.Stand;

    private static string? Prop(CadCommandDto command, string key) =>
        command.Properties is not null && command.Properties.TryGetValue(key, out var v) ? v : null;

    private static float PropFloat(CadCommandDto command, string key, float fallback)
    {
        var raw = Prop(command, key);
        return raw is not null && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }

    private static CadCommandResultDto Ok(string id, string message, string[]? ids = null) =>
        new() { Ok = true, ActionId = id, Message = message, Paths = ids };

    private static CadCommandResultDto Fail(string id, string message, string code) =>
        new() { Ok = false, ActionId = id, Message = message, ErrorCode = code };
}
