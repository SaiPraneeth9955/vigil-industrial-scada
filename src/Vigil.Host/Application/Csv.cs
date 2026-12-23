using System.Text;

namespace Vigil.Host.Application;

public static class Csv
{
    public static byte[] Encode(params IEnumerable<string?>[] rows)
    {
        var builder = new StringBuilder();
        foreach (var row in rows)
        {
            builder.AppendJoin(',', row.Select(Escape));
            builder.Append("\r\n");
        }
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    private static string Escape(string? value)
    {
        value ??= "";
        var trimmed = value.TrimStart();
        if ((value.Length > 0 && value[0] is '\r' or '\n' or '\t') ||
            (trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@' &&
                !decimal.TryParse(trimmed, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out _)))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
