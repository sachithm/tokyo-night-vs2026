# Tokyo Night Dark 2026

A Visual Studio theme with dark violet tool windows, muted editor comments, and distinct backgrounds for added and removed code. The [colour reference](docs/colours.md) lists the final foreground and background of all 2,984 named elements across 81 Visual Studio categories.

| Where | Colour | Channel |
| --- | --- | --- |
| Tool windows and command bar menu background gradient start | `#16161e` | Background |
| Editor comments and XML documentation text | `#51597d` | Foreground |
| Editor strings | `#9ece6a` | Foreground |
| Added lines / changed words on added lines | `#20303b` / `#294854` | Background |
| Removed lines / changed words on removed lines | `#37222c` / `#432c36` | Background |

## Build, test and install

From the repository root, with the .NET 10 SDK installed, run:

```sh
dotnet test ThemeGen.Tests
dotnet run --project ThemeGen -- build
```

Open `out/TokyoNightDark2026.vsix` on Windows to install the theme, restart Visual Studio, then select **Tokyo Night Dark 2026** in the colour theme settings. The generator also writes the standalone `.pkgdef` and a fresh `out/colours.md`.

## Edit the colours

The generator embeds two editable snapshots: [Visual Studio Dark](ThemeGen/Palettes/Dark.tsv) and [Tokyo Night Dark](ThemeGen/Palettes/Tokyo.tsv). Builds read both from the generator assembly. Each category heading contains its GUID and name. Each tab-separated entry below it contains the Visual Studio element name, background, and foreground. Literal colours use `#RRGGBBAA`, a dash leaves a channel unset, and `tN:xxxxxxxx` preserves a typed Visual Studio value.

Tokyo entries take priority when both snapshots define an element. For Dark-only elements, the [generator](ThemeGen/Program.cs) applies its manual and learned colour mappings, then the comment and diff overrides. The package declares Visual Studio Dark as its fallback for elements outside the published mapping.

After an intentional change, rebuild and copy `out/colours.md` to `docs/colours.md`. Use `dotnet run --project ThemeGen -- inspect "comment"` to compare matching source and final entries, or `dotnet run --project ThemeGen -- findcolor 51597d` to find every use of an RGB value. The regression test pins the original packaged theme and checks the published colour reference. Update the expected digest only after reviewing an intentional output change.
