using Novolis.Visual.Definitions;

namespace Novolis.Avalonia.AssetStudio;

internal static class AssetStudioVisualValueParser
{
    internal static bool TryParse(VisualValue template, string? text, out VisualValue value) =>
        template switch
        {
            ScalarValue scalar => TryParseScalar(scalar, text, out value),
            IntegerValue integer => TryParseInteger(integer, text, out value),
            BooleanValue => TryParseBoolean(text, out value),
            TextValue => TryParseText(text, out value),
            ColorValue color => TryParseColor(color, text, out value),
            _ => Fail(template, out value),
        };

    static bool Fail(VisualValue template, out VisualValue value)
    {
        value = template;
        return false;
    }

    static bool TryParseScalar(ScalarValue scalar, string? text, out VisualValue value)
    {
        value = scalar;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        if (!double.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var number))
            return false;
        value = new ScalarValue(number, scalar.Unit);
        return true;
    }

    static bool TryParseInteger(IntegerValue integer, string? text, out VisualValue value)
    {
        value = integer;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        if (!long.TryParse(text, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var whole))
            return false;
        value = new IntegerValue(whole, integer.Unit);
        return true;
    }

    static bool TryParseBoolean(string? text, out VisualValue value)
    {
        value = default!;
        if (string.IsNullOrWhiteSpace(text) || !bool.TryParse(text, out var boolean))
            return false;
        value = new BooleanValue(boolean);
        return true;
    }

    static bool TryParseText(string? text, out VisualValue value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = default!;
            return false;
        }

        value = new TextValue(text);
        return true;
    }

    static bool TryParseColor(ColorValue color, string? text, out VisualValue value)
    {
        value = color;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 3 or > 4 || !TryParseColorParts(parts, out var values))
            return false;

        value = new ColorValue(
            values[0],
            values[1],
            values[2],
            values.Length == 4 ? values[3] : color.Alpha,
            color.ColorSpace);
        return true;
    }

    static bool TryParseColorParts(string[] parts, out double[] values)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        values = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], System.Globalization.NumberStyles.Float, culture, out values[i]))
            {
                values = [];
                return false;
            }
        }

        return true;
    }
}