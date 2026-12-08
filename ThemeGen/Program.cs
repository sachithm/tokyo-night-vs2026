using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

// ---------- data model ----------

record ColorEntry(string Name, byte BgType, uint Bg, byte FgType, uint Fg)
{
    public static string ColorStr(byte type, uint c) => type switch
    {
        0 => "-",
        1 => $"#{(c >> 16) & 0xFF:x2}{(c >> 8) & 0xFF:x2}{c & 0xFF:x2}{(c >> 24) & 0xFF:x2}", // RRGGBBAA
        _ => $"t{type}:{c:x8}"
    };
    public override string ToString() => $"{Name}  bg={ColorStr(BgType, Bg)} fg={ColorStr(FgType, Fg)}";
}

class Category
{
    public required Guid Guid;
    public required string Name;
    public Dictionary<string, ColorEntry> Entries = new(StringComparer.OrdinalIgnoreCase);
}

class Theme
{
    // keyed by category GUID
    public Dictionary<Guid, Category> Categories = new();

    public Category GetOrAdd(Guid g, string name)
    {
        if (!Categories.TryGetValue(g, out var c))
            Categories[g] = c = new Category { Guid = g, Name = name };
        return c;
    }
}

static class Pkgdef
{
    // Parses a pkgdef file, returning (themeGuid, categoryKeyName, dataBlob) tuples.
    public static List<(Guid Theme, string CategoryKey, byte[] Data)> ParseFile(string path)
    {
        var result = new List<(Guid, string, byte[])>();
        var lines = File.ReadAllLines(path);
        var keyRx = new Regex(@"^\[\$RootKey\$\\Themes\\(\{[0-9a-fA-F-]{36}\})(?:\\(.+))?\]\s*$");
        Guid curTheme = Guid.Empty;
        string? curCat = null;

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith('['))
            {
                var m = keyRx.Match(line);
                if (m.Success)
                {
                    curTheme = Guid.Parse(m.Groups[1].Value);
                    curCat = m.Groups[2].Success ? m.Groups[2].Value : null;
                }
                else { curTheme = Guid.Empty; curCat = null; }
                continue;
            }
            if (curTheme == Guid.Empty || curCat == null) continue;
            if (!line.StartsWith("\"Data\"=hex:", StringComparison.OrdinalIgnoreCase)) continue;

            var sb = new StringBuilder(line["\"Data\"=hex:".Length..]);
            while (sb.Length > 0 && sb[^1] == '\\')
            {
                sb.Length--; // drop continuation backslash
                i++;
                if (i >= lines.Length) break;
                sb.Append(lines[i].Trim());
            }
            var hex = sb.ToString().Replace(" ", "").TrimEnd(',');
            var parts = hex.Split(',', StringSplitOptions.RemoveEmptyEntries);
            var bytes = new byte[parts.Length];
            for (int b = 0; b < parts.Length; b++) bytes[b] = Convert.ToByte(parts[b], 16);
            result.Add((curTheme, curCat, bytes));
        }
        return result;
    }

    // Parses the binary theme blob. Colors stored as bytes R,G,B,A -> uint 0xAARRGGBB.
    public static List<(Guid CatGuid, List<ColorEntry> Entries)> ParseBlob(byte[] data, string context)
    {
        using var ms = new MemoryStream(data);
        using var r = new BinaryReader(ms);
        uint cbSize = r.ReadUInt32();
        uint version = r.ReadUInt32();
        if (cbSize != data.Length) throw new InvalidDataException($"{context}: cbSize {cbSize} != blob length {data.Length}");
        if (version != 11) throw new InvalidDataException($"{context}: unexpected version {version}");
        uint catCount = r.ReadUInt32();
        var cats = new List<(Guid, List<ColorEntry>)>();
        for (int c = 0; c < catCount; c++)
        {
            var guid = new Guid(r.ReadBytes(16));
            uint entryCount = r.ReadUInt32();
            var entries = new List<ColorEntry>((int)entryCount);
            for (int e = 0; e < entryCount; e++)
            {
                int nameLen = r.ReadInt32();
                if (nameLen < 0 || nameLen > 1000) throw new InvalidDataException($"{context}: bad name length {nameLen} at 0x{ms.Position - 4:x}");
                string name = Encoding.UTF8.GetString(r.ReadBytes(nameLen));
                byte bgType = r.ReadByte();
                uint bg = bgType != 0 ? ReadColor(r) : 0;
                byte fgType = r.ReadByte();
                uint fg = fgType != 0 ? ReadColor(r) : 0;
                entries.Add(new ColorEntry(name, bgType, bg, fgType, fg));
            }
            cats.Add((guid, entries));
        }
        if (ms.Position != data.Length) throw new InvalidDataException($"{context}: {data.Length - ms.Position} trailing bytes");
        return cats;
    }

    static uint ReadColor(BinaryReader r)
    {
        byte rr = r.ReadByte(), g = r.ReadByte(), b = r.ReadByte(), a = r.ReadByte();
        return (uint)(a << 24 | rr << 16 | g << 8 | b);
    }

    public static void WriteColor(BinaryWriter w, uint c)
    {
        w.Write((byte)((c >> 16) & 0xFF)); // R
        w.Write((byte)((c >> 8) & 0xFF));  // G
        w.Write((byte)(c & 0xFF));         // B
        w.Write((byte)((c >> 24) & 0xFF)); // A
    }
}

// ---------- program ----------

class Program
{
    static readonly Guid DarkGuid = Guid.Parse("1ded0138-47ce-435e-84ef-9ec1f439b749");
    static readonly Guid TokyoGuid = Guid.Parse("d6e5755e-3470-4c49-83c0-5eee1c232b4e");

    static Theme Load(IEnumerable<string> files, Guid themeGuid)
    {
        var theme = new Theme();
        foreach (var f in files)
        {
            foreach (var (tg, catKey, data) in Pkgdef.ParseFile(f))
            {
                if (tg != themeGuid) continue;
                foreach (var (catGuid, entries) in Pkgdef.ParseBlob(data, $"{Path.GetFileName(f)}::{catKey}"))
                {
                    var cat = theme.GetOrAdd(catGuid, catKey);
                    foreach (var e in entries) cat.Entries[e.Name] = e; // last wins
                }
            }
        }
        return theme;
    }

    static void Main(string[] args)
    {
        string vsRoot = @"C:\Program Files\Microsoft Visual Studio\18\Professional";
        string tokyoPkgdef = Environment.ExpandEnvironmentVariables(
            @"%LOCALAPPDATA%\Microsoft\VisualStudio\18.0_44d0f0f0\Extensions\ssmb3wzv.ed2\Tokyo Night Dark.pkgdef");

        var darkFiles = Directory.EnumerateFiles(vsRoot, "*.pkgdef", SearchOption.AllDirectories)
            .Where(f => { try { return File.ReadAllText(f).Contains("Themes\\{1ded0138", StringComparison.OrdinalIgnoreCase); } catch { return false; } })
            .ToList();

        Console.WriteLine($"Dark theme source files: {darkFiles.Count}");
        var dark = Load(darkFiles, DarkGuid);
        var tokyo = Load(new[] { tokyoPkgdef }, TokyoGuid);

        Console.WriteLine($"Dark:  {dark.Categories.Count} categories, {dark.Categories.Values.Sum(c => c.Entries.Count)} entries");
        Console.WriteLine($"Tokyo: {tokyo.Categories.Count} categories, {tokyo.Categories.Values.Sum(c => c.Entries.Count)} entries");

        var mode = args.Length > 0 ? args[0] : "analyze";
        if (mode == "analyze") Analyze(dark, tokyo);
        else if (mode == "build") Build(dark, tokyo, @"C:\code\tokyo-night-vs2026\out");
        else if (mode == "lightbg")
        {
            // list built entries with opaque, light backgrounds (possible light surfaces)
            var built = Load(new[] { @"C:\code\tokyo-night-vs2026\out\TokyoNightDark2026.pkgdef" }, NewThemeGuid);
            foreach (var cat in built.Categories.Values.OrderBy(c => c.Name))
                foreach (var e in cat.Entries.Values.OrderBy(e => e.Name))
                {
                    if (e.BgType != 1 || (e.Bg >> 24) != 0xFF) continue;
                    int r = (int)(e.Bg >> 16) & 0xFF, g = (int)(e.Bg >> 8) & 0xFF, b = (int)e.Bg & 0xFF;
                    if (0.299 * r + 0.587 * g + 0.114 * b < 140) continue;
                    Console.WriteLine($"[{cat.Name}] {e}");
                }
        }
        else if (mode == "findcolor")
        {
            // args[1] = rgb hex like 787c99; prints built entries using that color (any alpha), with dark/tokyo sources
            uint rgb = Convert.ToUInt32(args[1], 16) & 0xFFFFFF;
            var built = Load(new[] { @"C:\code\tokyo-night-vs2026\out\TokyoNightDark2026.pkgdef" }, NewThemeGuid);
            foreach (var cat in built.Categories.Values.OrderBy(c => c.Name))
            {
                dark.Categories.TryGetValue(cat.Guid, out var dcat);
                tokyo.Categories.TryGetValue(cat.Guid, out var tcat);
                foreach (var e in cat.Entries.Values.OrderBy(e => e.Name))
                {
                    bool hit = (e.BgType == 1 && (e.Bg & 0xFFFFFF) == rgb) || (e.FgType == 1 && (e.Fg & 0xFFFFFF) == rgb);
                    if (!hit) continue;
                    ColorEntry? de = null, te = null;
                    dcat?.Entries.TryGetValue(e.Name, out de);
                    tcat?.Entries.TryGetValue(e.Name, out te);
                    string F(ColorEntry? x) => x == null ? "(none)" : $"bg={ColorEntry.ColorStr(x.BgType, x.Bg)} fg={ColorEntry.ColorStr(x.FgType, x.Fg)}";
                    Console.WriteLine($"[{cat.Name}] {e.Name,-55} dark: {F(de),-30} tokyo: {F(te),-30} built: {F(e)}");
                }
            }
        }
        else if (mode == "compare")
        {
            // args[1] = path to reference pkgdef built for VS2026; find its theme guid automatically
            var text = File.ReadAllText(args[1]);
            var g = Regex.Matches(text, @"\[\$RootKey\$\\Themes\\(\{[0-9a-fA-F-]{36}\})")
                .Select(m => Guid.Parse(m.Groups[1].Value)).GroupBy(x => x).OrderByDescending(x => x.Count()).First().Key;
            var reference = Load(new[] { args[1] }, g);
            Console.WriteLine($"Reference theme {g}: {reference.Categories.Count} categories, {reference.Categories.Values.Sum(c => c.Entries.Count)} entries");
            var built = Load(new[] { @"C:\code\tokyo-night-vs2026\out\TokyoNightDark2026.pkgdef" }, NewThemeGuid);
            foreach (var cat in reference.Categories.Values.OrderBy(c => c.Name))
            {
                built.Categories.TryGetValue(cat.Guid, out var bcat);
                var extra = cat.Entries.Values.Where(e => bcat == null || !bcat.Entries.ContainsKey(e.Name)).ToList();
                if (bcat == null) Console.WriteLine($"\n== category MISSING from built: [{cat.Name}] {cat.Guid} ({cat.Entries.Count} entries) ==");
                else if (extra.Count > 0) Console.WriteLine($"\n== [{cat.Name}] {extra.Count} entries missing from built ==");
                foreach (var e in extra) Console.WriteLine($"  {e}");
            }
        }
        else if (mode == "inspect")
        {
            var rx = new Regex(args[1], RegexOptions.IgnoreCase);
            var built = Load(new[] { @"C:\code\tokyo-night-vs2026\out\TokyoNightDark2026.pkgdef" }, NewThemeGuid);
            foreach (var cat in built.Categories.Values.OrderBy(c => c.Name))
            {
                dark.Categories.TryGetValue(cat.Guid, out var dcat);
                tokyo.Categories.TryGetValue(cat.Guid, out var tcat);
                foreach (var e in cat.Entries.Values.Where(e => rx.IsMatch(e.Name)).OrderBy(e => e.Name))
                {
                    ColorEntry? de = null, te = null;
                    dcat?.Entries.TryGetValue(e.Name, out de);
                    tcat?.Entries.TryGetValue(e.Name, out te);
                    string F(ColorEntry? x) => x == null ? "(none)" : $"bg={ColorEntry.ColorStr(x.BgType, x.Bg)} fg={ColorEntry.ColorStr(x.FgType, x.Fg)}";
                    Console.WriteLine($"[{cat.Name}] {e.Name,-60} dark: {F(de),-28} tokyo: {F(te),-28} built: {F(e)}");
                }
            }
        }
        else if (mode == "verify")
        {
            var built = Load(new[] { @"C:\code\tokyo-night-vs2026\out\TokyoNightDark2026.pkgdef" }, NewThemeGuid);
            Console.WriteLine($"\nVerify: {built.Categories.Count} categories, {built.Categories.Values.Sum(c => c.Entries.Count)} entries parsed back OK");
            Console.WriteLine("\n--- comment entries in built theme ---");
            foreach (var cat in built.Categories.Values.OrderBy(c => c.Name))
                foreach (var e in cat.Entries.Values.Where(e => e.Name.Contains("comment", StringComparison.OrdinalIgnoreCase)))
                    Console.WriteLine($"  [{cat.Name}] {e}");
            Console.WriteLine("\n--- deltadiff entries in built theme ---");
            foreach (var cat in built.Categories.Values)
                foreach (var e in cat.Entries.Values.Where(e => e.Name.StartsWith("deltadiff", StringComparison.OrdinalIgnoreCase)))
                    Console.WriteLine($"  [{cat.Name}] {e}");
        }
    }

    // ---------- build ----------

    static readonly Guid NewThemeGuid = Guid.Parse("b0a3c716-2f8e-4d11-9a4b-6c1e5d2f8a37");
    const string ThemeName = "Tokyo Night Dark 2026";
    const string VsixId = "TokyoNightDark2026.b0a3c716-2f8e-4d11-9a4b-6c1e5d2f8a37";
    const string VsixVersion = "1.6";

    // Hand-curated map for VS Dark colors (RGB, alpha ff). Takes priority over the learned map.
    static readonly Dictionary<uint, uint> ManualMap = new()
    {
        // VS 2026 fluent surface grays -> Tokyo Night purple-tinted elevations.
        // The user wants dark purple (#1a1b26 family), not near-black, on these surfaces.
        [0xff0a0a0a] = 0xff101014, [0xff131313] = 0xff14141b, [0xff181818] = 0xff16161e,
        [0xff202020] = 0xff1a1b26, [0xff242424] = 0xff1a1b26, [0xff252525] = 0xff1a1b26,
        [0xff262626] = 0xff1a1b26, [0xff282828] = 0xff1e202e, [0xff2c2c2c] = 0xff202330,
        [0xff2c2c2f] = 0xff202330, [0xff2d2d2d] = 0xff1a1b26, [0xff303030] = 0xff24283b,
        [0xff333333] = 0xff24283b,
        [0xff373737] = 0xff292e42, [0xff3a3a3a] = 0xff292e42, [0xff4b4b4b] = 0xff3b4261,
        // neutrals -> Tokyo Night blue-tinted neutrals
        [0xff1c1c1c] = 0xff16161e, [0xff333337] = 0xff292e42, [0xff454545] = 0xff3b4261,
        [0xff505050] = 0xff414868, [0xff555555] = 0xff545c7e, [0xff656565] = 0xff565f89,
        [0xff686868] = 0xff565f89, [0xffa2a4a5] = 0xffa9b1d6, [0xffa6a6a6] = 0xffa9b1d6,
        [0xffaeaeae] = 0xffa9b1d6, [0xffdadada] = 0xffc0caf5,
        // reds
        [0xff8c2f2f] = 0xff914c54, [0xffd85050] = 0xffdb4b4b, [0xfffc3e36] = 0xffdb4b4b,
        [0xffff0000] = 0xffdb4b4b, [0xffff6666] = 0xfff7768e, [0xffff7971] = 0xfff7768e,
        [0xffea7e85] = 0xfff7768e, [0xffdc626d] = 0xfff7768e, [0xfff1bbbd] = 0xfff7768e,
        // blues / cyans
        [0xff92caf4] = 0xff7dcfff, [0xff7dbad7] = 0xff7dcfff, [0xff60cdff] = 0xff7dcfff,
        [0xff9bd1e1] = 0xff7dcfff, [0xff3595de] = 0xff7aa2f7,
        // greens
        [0xff9ad39a] = 0xff9ece6a, [0xff95db7d] = 0xff9ece6a, [0xff75bf5b] = 0xff9ece6a,
        // purples
        [0xffc563bd] = 0xffbb9af7, [0xffca79ec] = 0xffbb9af7, [0xff9184ee] = 0xffbb9af7,
        [0xffd2ccf8] = 0xffc0caf5,
        // yellows / oranges
        [0xffffdba3] = 0xffe0af68, [0xffe9d585] = 0xffe0af68,
    };

    static void Build(Theme dark, Theme tokyo, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var learned = LearnMapping(dark, tokyo);

        int viaTokyo = 0, viaLearned = 0, viaManual = 0, viaNearest = 0, kept = 0;
        var keptColors = new Dictionary<uint, int>();

        uint MapColor(uint c)
        {
            // Fully transparent colors (VS 2026 fluent Shell fills are #ffffff00 etc.) must stay
            // transparent — recoloring them paints menus/toolbars/status chips solid.
            if ((c >> 24) == 0) { kept++; return c; }
            if (ManualMap.TryGetValue(c, out var t)) { viaManual++; return t; }
            if (learned.TryGetValue(c, out t)) { viaLearned++; return t; }
            // nearest learned/manual neutral, same alpha, both near-gray
            if (Chroma(c) <= 28)
            {
                uint best = 0; long bestD = long.MaxValue;
                foreach (var kv in learned.Concat(ManualMap))
                {
                    if ((kv.Key >> 24) != (c >> 24) || Chroma(kv.Key) > 28) continue;
                    long d = Dist(kv.Key, c);
                    if (d < bestD) { bestD = d; best = kv.Value; }
                }
                if (bestD <= 56 * 56) { viaNearest++; return best; }
            }
            kept++; keptColors[c] = keptColors.GetValueOrDefault(c) + 1;
            return c;
        }

        static int Chroma(uint c)
        {
            int r = (int)(c >> 16) & 0xFF, g = (int)(c >> 8) & 0xFF, b = (int)c & 0xFF;
            return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
        }
        static long Dist(uint x, uint y)
        {
            // cast before subtracting: uint - uint wraps around for negative deltas
            long dr = (long)((x >> 16) & 0xFF) - (long)((y >> 16) & 0xFF);
            long dg = (long)((x >> 8) & 0xFF) - (long)((y >> 8) & 0xFF);
            long db = (long)(x & 0xFF) - (long)(y & 0xFF);
            return dr * dr + dg * dg + db * db;
        }

        // merge: tokyo wins where defined; dark-only entries get recolored
        var result = new Theme();
        var tokyoDefined = new HashSet<(Guid, string)>();
        foreach (var g in dark.Categories.Keys.Union(tokyo.Categories.Keys))
        {
            dark.Categories.TryGetValue(g, out var dcat);
            tokyo.Categories.TryGetValue(g, out var tcat);
            var cat = result.GetOrAdd(g, dcat?.Name ?? tcat!.Name);
            if (dcat != null)
                foreach (var e in dcat.Entries.Values)
                {
                    if (tcat != null && tcat.Entries.TryGetValue(e.Name, out var te))
                    { cat.Entries[e.Name] = te; tokyoDefined.Add((g, te.Name.ToLowerInvariant())); viaTokyo++; }
                    else
                        cat.Entries[e.Name] = e with
                        {
                            Bg = e.BgType == 1 ? MapColor(e.Bg) : e.Bg,
                            Fg = e.FgType == 1 ? MapColor(e.Fg) : e.Fg,
                        };
                }
            if (tcat != null)
                foreach (var e in tcat.Entries.Values)
                    if (!cat.Entries.ContainsKey(e.Name))
                    { cat.Entries[e.Name] = e; tokyoDefined.Add((g, e.Name.ToLowerInvariant())); viaTokyo++; }
        }

        ApplyFixes(result, tokyoDefined);

        Console.WriteLine($"\nBuild: {result.Categories.Count} categories, {result.Categories.Values.Sum(c => c.Entries.Count)} entries");
        Console.WriteLine($"  tokyo verbatim: {viaTokyo}, learned map: {viaLearned}, manual map: {viaManual}, nearest-neutral: {viaNearest}, kept as-is: {kept}");
        Console.WriteLine($"  kept distinct colors (top 25): {string.Join(", ", keptColors.OrderByDescending(kv => kv.Value).Take(25).Select(kv => $"{ColorEntry.ColorStr(1, kv.Key)}x{kv.Value}"))}");

        string pkgdefPath = Path.Combine(outDir, "TokyoNightDark2026.pkgdef");
        WritePkgdef(result, pkgdefPath);
        BuildVsix(pkgdefPath, Path.Combine(outDir, "TokyoNightDark2026.vsix"));
        Console.WriteLine($"\nWrote {pkgdefPath}");
        Console.WriteLine($"Wrote {Path.Combine(outDir, "TokyoNightDark2026.vsix")}");
    }

    static void ApplyFixes(Theme theme, HashSet<(Guid, string)> tokyoDefined)
    {
        // Tokyo Cat Dark (VS Code): comment = #51597D, doc tag names = #646E9C, doc attributes = #5A638C
        const uint DimComment = 0xff444b6a;
        const uint Comment = 0xff51597d;
        const uint DocTag = 0xff646e9c;
        const uint DocAttr = 0xff5a638c;

        int commentFixes = 0;
        foreach (var cat in theme.Categories.Values)
        {
            foreach (var name in cat.Entries.Keys.ToList())
            {
                var e = cat.Entries[name];
                if (!e.Name.Contains("comment", StringComparison.OrdinalIgnoreCase)) continue;
                // Recolor only entries actually rendered in the dim comment color; UI elements that
                // merely have "comment" in their name (anchor points, designer shapes) keep their colors.
                if (!(e.FgType == 1 && e.Fg == DimComment)) continue;
                cat.Entries[name] = e with { FgType = 1, Fg = Comment };
                commentFixes++;
            }
        }

        // The whole doc-comment block stays muted in Tokyo Cat Dark — override the old theme's
        // colorful xml doc tag colors (red names, purple/green attributes).
        var docOverrides = new (string Name, uint Fg)[]
        {
            ("xml doc comment - name", DocTag),
            ("xml doc comment - attribute name", DocAttr),
            ("xml doc comment - attribute quotes", DocAttr),
            ("xml doc comment - attribute value", DocAttr),
            ("xml doc comment - cdata section", DocAttr),
            ("XML Doc Tag", DocTag),
        };
        foreach (var cat in theme.Categories.Values)
        {
            if (!cat.Name.Contains("Text Editor", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var (n, fg) in docOverrides)
                if (cat.Entries.TryGetValue(n, out var e))
                { cat.Entries[n] = e with { FgType = 1, Fg = fg }; commentFixes++; }
        }

        // Tokyo Night diff backgrounds (from tokyonight.nvim palette) instead of VS's saturated ones.
        var overrides = new (string Cat, string Name, uint? Bg, uint? Fg)[]
        {
            ("Text Editor MEF Items", "deltadiff.add.line", 0xff20303b, null),
            ("Text Editor MEF Items", "deltadiff.remove.line", 0xff37222c, null),
            ("Text Editor MEF Items", "deltadiff.add.word", 0xff294854, 0u),   // fg 0 => use syntax color
            ("Text Editor MEF Items", "deltadiff.remove.word", 0xff432c36, 0u),
            ("Text Editor MEF Items", "deltadiff.overview.color", 0xff16161e, 0xff414868),
            // VS Code Tokyo Cat: editorInlayHint fg #969696, bg #7e83b205 (composited over #1a1b26)
            ("Text Editor MEF Items", "inline hints", 0xff1c1d29, 0xff969696),
            ("Output Window", "inlay hints parameter", 0xff1c1d29, 0xff969696),
            ("Output Window", "inlay hints type", 0xff1c1d29, 0xff969696),
            // Code coverage: Tokyo-tinted red/amber/teal backgrounds with readable light text
            // (VS Dark uses light pastel bgs + black text, which the mapper mangled)
            ("Text Editor Text Marker Items", "Coverage Not Touched Area", 0xff46232b, 0xffc0caf5),
            ("Text Editor Text Marker Items", "Coverage Partially Touched Area", 0xff453a24, 0xffc0caf5),
            ("Text Editor Text Marker Items", "Coverage Touched Area", 0xff284c58, 0xffc0caf5),
            // CodeLens: VS 2026 dims the indicator text, so the old #787c99 renders near-invisible.
            // Brighten the base so the dimmed result stays readable.
            ("CodeSense", "IndicatorText", null, 0xffa9b1d6),
            ("CodeSense", "IndicatorTextDisabled", null, 0xff565f89),
            ("CodeSense", "IndicatorTextHovered", null, 0xffc0caf5),
            ("CodeSense", "IndicatorSeparator", null, 0xff3b4261),
            // active line number (VS Code: editorLineNumber.activeForeground #737aa2)
            ("Text Editor MEF Items", "Selected Line Number", null, 0xff737aa2),
            // ReSharper Code Vision text ("N references | authors, changes") — R# registers this
            // classification itself; without a theme entry it derives an unreadably dim color.
            ("Text Editor MEF Items", "ReSharper InterLine Adornment", 0u, 0xff737aa2),
        };
        int diffFixes = 0;
        foreach (var (catName, name, bg, fg) in overrides)
        {
            var cat = theme.Categories.Values.FirstOrDefault(c => c.Name.Equals(catName, StringComparison.OrdinalIgnoreCase));
            if (cat == null) { Console.WriteLine($"  !! override category missing: [{catName}]"); continue; }
            if (!cat.Entries.TryGetValue(name, out var e)) e = new ColorEntry(name, 0, 0, 0, 0); // create
            if (bg != null) e = e with { BgType = (byte)(bg == 0 ? 0 : 1), Bg = bg.Value };
            if (fg != null) e = e with { FgType = (byte)(fg == 0 ? 0 : 1), Fg = fg.Value };
            cat.Entries[name] = e;
            diffFixes++;
        }
        Console.WriteLine($"Fixes applied: {commentFixes} comment entries, {diffFixes} diff entries");
    }

    static void WritePkgdef(Theme theme, string path)
    {
        var sb = new StringBuilder();
        string root = $"$RootKey$\\Themes\\{{{NewThemeGuid}}}";
        sb.AppendLine($"[{root}]");
        sb.AppendLine($"@=\"{ThemeName}\"");
        sb.AppendLine($"\"Name\"=\"{ThemeName}\"");
        sb.AppendLine($"\"FallbackId\"=\"{{{DarkGuid}}}\"");
        sb.AppendLine();

        foreach (var cat in theme.Categories.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0);              // cbSize placeholder
                w.Write(11);             // version
                w.Write(1);              // category count
                w.Write(cat.Guid.ToByteArray());
                w.Write(cat.Entries.Count);
                foreach (var e in cat.Entries.Values)
                {
                    var nameBytes = Encoding.UTF8.GetBytes(e.Name);
                    w.Write(nameBytes.Length);
                    w.Write(nameBytes);
                    w.Write(e.BgType);
                    if (e.BgType != 0) Pkgdef.WriteColor(w, e.Bg);
                    w.Write(e.FgType);
                    if (e.FgType != 0) Pkgdef.WriteColor(w, e.Fg);
                }
                w.Seek(0, SeekOrigin.Begin);
                w.Write((uint)ms.Length);
            }
            var data = ms.ToArray();

            sb.AppendLine($"[{root}\\{cat.Name}]");
            sb.Append("\"Data\"=hex:");
            for (int i = 0; i < data.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                    if (i % 32 == 0) sb.AppendLine("\\").Append("      ");
                }
                sb.Append(data[i].ToString("x2"));
            }
            sb.AppendLine();
            sb.AppendLine();
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    static void BuildVsix(string pkgdefPath, string vsixPath)
    {
        string pkgdefName = Path.GetFileName(pkgdefPath);
        long pkgdefSize = new FileInfo(pkgdefPath).Length;

        string manifest = $"""
            <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
              <Metadata>
                <Identity Id="{VsixId}" Version="{VsixVersion}" Language="en-US" Publisher="Sachith Mendis" />
                <DisplayName>{ThemeName}</DisplayName>
                <Description xml:space="preserve">Tokyo Night Dark rebuilt for Visual Studio 2026: full token coverage for new panels, readable doc comments in diff views, Tokyo Night diff colors.</Description>
              </Metadata>
              <Installation>
                <InstallationTarget Id="Microsoft.VisualStudio.Community" Version="[17.14,19.0)">
                  <ProductArchitecture>amd64</ProductArchitecture>
                </InstallationTarget>
                <InstallationTarget Id="Microsoft.VisualStudio.Pro" Version="[17.14,19.0)">
                  <ProductArchitecture>amd64</ProductArchitecture>
                </InstallationTarget>
                <InstallationTarget Id="Microsoft.VisualStudio.Enterprise" Version="[17.14,19.0)">
                  <ProductArchitecture>amd64</ProductArchitecture>
                </InstallationTarget>
              </Installation>
              <Dependencies>
                <Dependency Id="Microsoft.Framework.NDP" DisplayName="Microsoft .NET Framework" Version="[4.5,)" />
              </Dependencies>
              <Assets>
                <Asset Type="Microsoft.VisualStudio.VsPackage" Path="{pkgdefName}" />
              </Assets>
              <Prerequisites>
                <Prerequisite Id="Microsoft.VisualStudio.Component.CoreEditor" Version="[17.14,19.0)" DisplayName="Visual Studio core editor" />
              </Prerequisites>
            </PackageManifest>
            """;

        string contentTypes = """
            <?xml version="1.0" encoding="utf-8"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="vsixmanifest" ContentType="text/xml" />
              <Default Extension="pkgdef" ContentType="text/plain" />
              <Default Extension="json" ContentType="application/json" />
            </Types>
            """;

        string catalog = $$"""
            {"manifestVersion":"1.1","info":{"id":"{{VsixId}},version={{VsixVersion}}","manifestType":"Extension"},"packages":[{"id":"Component.{{VsixId}}","version":"{{VsixVersion}}","type":"Component","extension":true,"dependencies":{"{{VsixId}}":"{{VsixVersion}}","Microsoft.VisualStudio.Component.CoreEditor":"[17.14,19.0)"},"localizedResources":[{"language":"en-US","title":"{{ThemeName}}","description":"Tokyo Night Dark rebuilt for Visual Studio 2026."}]},{"id":"{{VsixId}}","version":"{{VsixVersion}}","type":"Vsix","payloads":[{"fileName":"TokyoNightDark2026.vsix","size":{{pkgdefSize}} }],"vsixId":"{{VsixId}}","extensionDir":"[installdir]\\Common7\\IDE\\Extensions\\tokyo26.thm","installSizes":{"targetDrive":{{pkgdefSize}} } }] }
            """;

        string manifestJson = $$"""
            {"id":"{{VsixId}}","version":"{{VsixVersion}}","type":"Vsix","vsixId":"{{VsixId}}","extensionDir":"[installdir]\\Common7\\IDE\\Extensions\\tokyo26.thm","files":[{"fileName":"/extension.vsixmanifest","sha256":null},{"fileName":"/{{pkgdefName}}","sha256":null}],"installSizes":{"targetDrive":{{pkgdefSize}} },"dependencies":{"Microsoft.VisualStudio.Component.CoreEditor":"[17.14,19.0)"} }
            """;

        File.Delete(vsixPath);
        using var zip = System.IO.Compression.ZipFile.Open(vsixPath, System.IO.Compression.ZipArchiveMode.Create);
        void AddText(string name, string content)
        {
            var entry = zip.CreateEntry(name);
            using var s = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            s.Write(content);
        }
        AddText("extension.vsixmanifest", manifest);
        AddText("[Content_Types].xml", contentTypes);
        AddText("catalog.json", catalog);
        AddText("manifest.json", manifestJson);
        zip.CreateEntryFromFile(pkgdefPath, pkgdefName);
    }

    static void Analyze(Theme dark, Theme tokyo)
    {
        // Category overlap
        var darkOnlyCats = dark.Categories.Keys.Except(tokyo.Categories.Keys).ToList();
        var tokyoOnlyCats = tokyo.Categories.Keys.Except(dark.Categories.Keys).ToList();
        Console.WriteLine($"\nCategories only in Dark ({darkOnlyCats.Count}): {string.Join(", ", darkOnlyCats.Select(g => dark.Categories[g].Name))}");
        Console.WriteLine($"Categories only in Tokyo ({tokyoOnlyCats.Count}): {string.Join(", ", tokyoOnlyCats.Select(g => tokyo.Categories[g].Name))}");

        // Entries in dark missing from tokyo, per shared category
        int missing = 0;
        foreach (var (g, dcat) in dark.Categories)
        {
            tokyo.Categories.TryGetValue(g, out var tcat);
            int m = dcat.Entries.Keys.Count(k => tcat == null || !tcat.Entries.ContainsKey(k));
            missing += m;
        }
        Console.WriteLine($"Dark entries with no Tokyo counterpart: {missing}");

        // Learned color mapping
        var map = LearnMapping(dark, tokyo);
        Console.WriteLine($"\nLearned color mappings (dark->tokyo): {map.Count} distinct dark colors");

        // Unmapped colors used by dark-only entries
        var unmapped = new Dictionary<uint, int>();
        foreach (var (g, dcat) in dark.Categories)
        {
            tokyo.Categories.TryGetValue(g, out var tcat);
            foreach (var e in dcat.Entries.Values)
            {
                if (tcat != null && tcat.Entries.ContainsKey(e.Name)) continue;
                foreach (var (t, c) in new[] { (e.BgType, e.Bg), (e.FgType, e.Fg) })
                    if (t == 1 && !map.ContainsKey(c))
                        unmapped[c] = unmapped.GetValueOrDefault(c) + 1;
            }
        }
        Console.WriteLine($"Distinct unmapped raw colors in dark-only entries: {unmapped.Count}");
        foreach (var (c, n) in unmapped.OrderByDescending(kv => kv.Value).Take(40))
            Console.WriteLine($"  {ColorEntry.ColorStr(1, c)}  x{n}");

        // Non-raw color types in use
        var types = new Dictionary<byte, int>();
        foreach (var cat in dark.Categories.Values.Concat(tokyo.Categories.Values))
            foreach (var e in cat.Entries.Values)
            { types[e.BgType] = types.GetValueOrDefault(e.BgType) + 1; types[e.FgType] = types.GetValueOrDefault(e.FgType) + 1; }
        Console.WriteLine($"\nColor type usage: {string.Join(", ", types.OrderBy(kv => kv.Key).Select(kv => $"type{kv.Key}={kv.Value}"))}");

        // Comment-related entries in Tokyo
        Console.WriteLine("\n--- Tokyo entries matching 'comment' ---");
        foreach (var cat in tokyo.Categories.Values.OrderBy(c => c.Name))
            foreach (var e in cat.Entries.Values.Where(e => e.Name.Contains("comment", StringComparison.OrdinalIgnoreCase)))
                Console.WriteLine($"  [{cat.Name}] {e}");

        // Diff-related entries in both
        Console.WriteLine("\n--- Dark entries matching diff/added/deleted ---");
        foreach (var cat in dark.Categories.Values.OrderBy(c => c.Name))
            foreach (var e in cat.Entries.Values.Where(e => Regex.IsMatch(e.Name, "diff|added|deleted", RegexOptions.IgnoreCase)))
                Console.WriteLine($"  [{cat.Name}] {e}");
        Console.WriteLine("\n--- Tokyo entries matching diff/added/deleted ---");
        foreach (var cat in tokyo.Categories.Values.OrderBy(c => c.Name))
            foreach (var e in cat.Entries.Values.Where(e => Regex.IsMatch(e.Name, "diff|added|deleted", RegexOptions.IgnoreCase)))
                Console.WriteLine($"  [{cat.Name}] {e}");
    }

    // For every entry present in both themes with raw colors on both sides, record dark->tokyo color pair.
    static Dictionary<uint, uint> LearnMapping(Theme dark, Theme tokyo)
    {
        var counts = new Dictionary<uint, Dictionary<uint, int>>();
        static double Lum(uint c) => (0.299 * ((c >> 16) & 0xFF) + 0.587 * ((c >> 8) & 0xFF) + 0.114 * (c & 0xFF)) / 255.0;
        void Add(uint from, uint to)
        {
            // Reject lightness inversions: one theme token pairing a dark surface with a light color
            // (converter artifacts in the source theme) must not recolor every token using that gray.
            if (Lum(from) < 0.40 && Lum(to) > 0.62) return;
            if (Lum(from) > 0.75 && Lum(to) < 0.15) return;
            // dark surfaces must stay dark: never brighten a near-black source into a mid-tone
            // (kills e.g. #202020 -> #787c99, which painted VS 2026 menu popups gray-blue)
            if (Lum(from) < 0.35 && Lum(to) - Lum(from) > 0.15) return;
            if (!counts.TryGetValue(from, out var d)) counts[from] = d = new();
            d[to] = d.GetValueOrDefault(to) + 1;
        }
        foreach (var (g, dcat) in dark.Categories)
        {
            if (!tokyo.Categories.TryGetValue(g, out var tcat)) continue;
            foreach (var de in dcat.Entries.Values)
            {
                if (!tcat.Entries.TryGetValue(de.Name, out var te)) continue;
                // never learn from fully transparent sources — their RGB is meaningless
                if (de.BgType == 1 && te.BgType == 1 && (de.Bg >> 24) != 0) Add(de.Bg, te.Bg);
                if (de.FgType == 1 && te.FgType == 1 && (de.Fg >> 24) != 0) Add(de.Fg, te.Fg);
            }
        }
        return counts.ToDictionary(kv => kv.Key, kv => kv.Value.OrderByDescending(x => x.Value).First().Key);
    }
}
