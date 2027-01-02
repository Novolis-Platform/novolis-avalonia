using System.Text.Json;

namespace Novolis.Avalonia.Cad.Session;

public static class CadSessionJsonDispatcher
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static object Dispatch(ICadSession session, string? method, JsonElement root)
    {
        ArgumentNullException.ThrowIfNull(session);
        return method switch
        {
            CadSessionMethodNames.Hello or "hello" => session.Hello(),
            CadSessionMethodNames.Snapshot or "snapshot" => session.Snapshot(),
            CadSessionMethodNames.Actions or "actions" => session.Actions(),
            CadSessionMethodNames.Subscribe or "subscribe" => Subscribe(session),
            CadSessionMethodNames.Command or "command" => session.Execute(ParseCommand(root)),
            _ => throw new InvalidOperationException($"Unknown method '{method}'"),
        };
    }

    public static CadCommandDto ParseCommand(JsonElement root) =>
        CadCommandDtoJsonReader.Parse(root);

    internal static async Task<object> DispatchAsync(ICadSession session, string? method, JsonElement root) =>
        method is CadSessionMethodNames.Command or "command"
            ? await session.ExecuteAsync(ParseCommand(root)).ConfigureAwait(false)
            : Dispatch(session, method, root);

    private static CadSubscribeResponseDto Subscribe(ICadSession session)
    {
        session.Subscribe();
        return new CadSubscribeResponseDto { Ok = true };
    }

}
