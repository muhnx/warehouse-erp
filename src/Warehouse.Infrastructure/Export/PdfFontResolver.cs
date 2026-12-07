using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfSharp.Fonts;

namespace Warehouse.Infrastructure.Export;

/// <summary>
/// Шрифт с кирилица за PDF. Под Windows се използва Arial от системната папка Fonts; в други среди
/// (например при тестове под Linux) – Liberation Sans или DejaVu Sans. Шрифтовете не се разпространяват с приложението.
/// </summary>
internal sealed class PdfFontResolver : IFontResolver
{
    public const string FamilyName = "ReportSans";

    private const string RegularFace = "ReportSans#Regular";
    private const string BoldFace = "ReportSans#Bold";

    private static readonly object Sync = new();
    private static bool _registered;

    private readonly Dictionary<string, byte[]> _cache = new(StringComparer.Ordinal);

    public static void EnsureRegistered()
    {
        lock (Sync)
        {
            if (_registered)
            {
                return;
            }

            // FontResolver може да се зададе само веднъж за процеса; друг компонент може да го е задал преди нас.
            GlobalFontSettings.FontResolver ??= new PdfFontResolver();
            _registered = true;
        }
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
        new(isBold ? BoldFace : RegularFace);

    public byte[]? GetFont(string faceName)
    {
        lock (_cache)
        {
            if (_cache.TryGetValue(faceName, out byte[]? cached))
            {
                return cached;
            }

            string path = Candidates(faceName == BoldFace).FirstOrDefault(File.Exists)
                ?? throw new InvalidOperationException("Не е намерен шрифт с кирилица (Arial, Liberation Sans или DejaVu Sans) за създаване на PDF.");
            byte[] data = File.ReadAllBytes(path);
            _cache[faceName] = data;
            return data;
        }
    }

    private static IEnumerable<string> Candidates(bool bold)
    {
        string windowsFonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (!string.IsNullOrEmpty(windowsFonts))
        {
            yield return Path.Combine(windowsFonts, bold ? "arialbd.ttf" : "arial.ttf");
            yield return Path.Combine(windowsFonts, bold ? "segoeuib.ttf" : "segoeui.ttf");
        }

        yield return bold ? "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf" : "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf";
        yield return bold ? "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf" : "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf";
        yield return bold ? "/usr/share/fonts/liberation-sans/LiberationSans-Bold.ttf" : "/usr/share/fonts/liberation-sans/LiberationSans-Regular.ttf";
    }
}
