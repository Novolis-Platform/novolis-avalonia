using Avalonia.Input;

namespace Novolis.Avalonia.Agent;

internal static class AgentKeyParse
{
    internal static bool TryParse(string name, out Key key)
    {
        key = Key.None;
        if (string.IsNullOrWhiteSpace(name))
            return false;

        if (Enum.TryParse(name, ignoreCase: true, out key) && key != Key.None)
            return true;

        key = name.Trim().ToLowerInvariant() switch
        {
            "enter" or "return" => Key.Enter,
            "tab" => Key.Tab,
            "escape" or "esc" => Key.Escape,
            "space" => Key.Space,
            "backspace" => Key.Back,
            "delete" or "del" => Key.Delete,
            "up" => Key.Up,
            "down" => Key.Down,
            "left" => Key.Left,
            "right" => Key.Right,
            _ => Key.None
        };
        return key != Key.None;
    }
}