using System.Globalization;

static class Palette
{
    public static Theme Load(string name)
    {
        using var stream = typeof(Palette).Assembly.GetManifestResourceStream($"ThemeGen.Palettes.{name}.tsv")
            ?? throw new FileNotFoundException($"Embedded palette {name} is missing.");
        using var reader = new StreamReader(stream);
        return Read(reader);
    }

    internal static Theme Read(TextReader reader)
    {
        var theme = new Theme();
        Category? category = null;
        while (reader.ReadLine() is string line)
        {
            var fields = line.Split('\t');
            if (fields.Length == 2 && fields[0].StartsWith('[') && fields[0].EndsWith(']'))
                category = theme.GetOrAdd(Guid.ParseExact(fields[0][1..^1], "D"), fields[1]);
            else if (fields.Length == 3 && category != null)
            {
                var (bgType, bg) = ParseColour(fields[1]);
                var (fgType, fg) = ParseColour(fields[2]);
                category.Entries.Add(fields[0], new ColorEntry(fields[0], bgType, bg, fgType, fg));
            }
            else throw new InvalidDataException($"Invalid palette row: {line}");
        }
        return theme;
    }

    static (byte, uint) ParseColour(string value)
    {
        if (value == "-") return (0, 0);
        if (value.Length == 9 && value[0] == '#')
        {
            uint rgba = uint.Parse(value.AsSpan(1), NumberStyles.AllowHexSpecifier);
            return (1, (rgba >> 8) | (rgba << 24));
        }
        var parts = value.Split(':');
        if (parts.Length == 2 && parts[0].StartsWith('t') && byte.TryParse(parts[0].AsSpan(1), out byte type)
            && type > 1 && parts[1].Length == 8 && uint.TryParse(parts[1], NumberStyles.AllowHexSpecifier, null, out uint raw))
            return (type, raw);
        throw new InvalidDataException($"Invalid colour: {value}");
    }

    public static void WriteReference(Theme theme, string path)
    {
        using var writer = File.CreateText(path);
        writer.WriteLine("# Visual Studio colour reference");
        writer.WriteLine();
        writer.WriteLine("Look up a Visual Studio element by category and token, or search for a hex value to find every use. Values use `#RRGGBBAA`. The final byte is opacity, from `00` (transparent) to `ff` (opaque). A dash means the theme leaves that channel unset. Values starting with `t` preserve a Visual Studio colour type and its raw value for the IDE to resolve.");
        foreach (var category in theme.Categories.Values.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            writer.WriteLine();
            writer.WriteLine($"## {category.Name}");
            writer.WriteLine();
            writer.WriteLine("| Visual Studio element | Background | Foreground |");
            writer.WriteLine("| --- | --- | --- |");
            foreach (var entry in category.Entries.Values.OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                string name = System.Net.WebUtility.HtmlEncode(entry.Name).Replace("|", "&#124;");
                writer.WriteLine($"| {name} | `{ColorEntry.ColorStr(entry.BgType, entry.Bg)}` | `{ColorEntry.ColorStr(entry.FgType, entry.Fg)}` |");
            }
        }
    }
}
