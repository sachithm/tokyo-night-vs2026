using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;

public class PaletteTests
{
    const string Header = "[80000000-0000-0000-0000-000000000001]\tEditor\n";

    [Test]
    public void ReadsColourChannelsAndPreservesAlphaAndTypedValues()
    {
        var palette = Palette.Read(new StringReader(Header + "Text\t#12345678\tt2:00170000\nComment\t-\t#ffffff00"));
        var entries = palette.Categories.Values.Single().Entries;
        Assert.That(entries["text"], Is.EqualTo(new ColorEntry("Text", 1, 0x78123456, 2, 0x00170000)));
        Assert.That(entries["comment"], Is.EqualTo(new ColorEntry("Comment", 0, 0, 1, 0x00ffffff)));
    }

    [TestCase("Text\t-\t-")]
    [TestCase(Header + "Text\t#12345\t-")]
    [TestCase(Header + "Text\tt2:bad\t-")]
    public void RejectsMalformedRows(string rows)
    {
        Assert.Throws<InvalidDataException>(() => Palette.Read(new StringReader(rows)));
    }

    [Test]
    public void PackagedThemeMatchesOriginalAndPublishedColourReference()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            Program.Build(Palette.Load("Dark"), Palette.Load("Tokyo"), directory.FullName);
            using var zip = ZipFile.OpenRead(Path.Combine(directory.FullName, "TokyoNightDark2026.vsix"));
            using var reader = new StreamReader(zip.GetEntry("TokyoNightDark2026.pkgdef")!.Open());
            var pkgdef = reader.ReadToEnd().ReplaceLineEndings("\r\n");
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pkgdef)));
            Assert.That(hash, Is.EqualTo("6DD99D1CC069E234FF88F85A250B0F12438D493C00CF71A46DCAAFE697D02B0C"));
            var published = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "colours.md"));
            var generated = File.ReadAllText(Path.Combine(directory.FullName, "colours.md"));
            Assert.That(generated.ReplaceLineEndings(), Is.EqualTo(published.ReplaceLineEndings()));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
