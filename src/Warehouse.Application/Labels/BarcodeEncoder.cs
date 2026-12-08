using System;
using System.Collections.Generic;
using System.Linq;
using Warehouse.Domain.Common;

namespace Warehouse.Application.Labels;

/// <summary>Вид баркод на етикета.</summary>
public enum BarcodeSymbology
{
    /// <summary>Без баркод.</summary>
    None = 0,

    /// <summary>EAN-13, ако стойността е валиден EAN-13 (или 12 цифри – контролната се изчислява), иначе Code 128.</summary>
    Auto = 1,

    Code128 = 2,

    Ean13 = 3,
}

/// <summary>Кодиран баркод: последователност от модули (true – черна черта) и текстът под баркода.</summary>
public sealed record BarcodePattern(BarcodeSymbology Symbology, string Text, IReadOnlyList<bool> Modules)
{
    /// <summary>Ширина в модули, без тихите зони.</summary>
    public int Width => Modules.Count;
}

/// <summary>Кодиране на Code 128 (набори B и C) и EAN-13 по стандартите ISO/IEC 15417 и ISO/IEC 15420.</summary>
public static class BarcodeEncoder
{
    private const int StartB = 104;
    private const int StartC = 105;
    private const int Stop = 106;

    /// <summary>Ширини на черти и интервали за стойностите 0–106 на Code 128 (106 е стоп символът).</summary>
    internal static readonly string[] Code128Patterns =
    {
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    };

    private static readonly string[] EanL = { "0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011" };
    private static readonly string[] EanG = { "0100111", "0110011", "0011011", "0100001", "0011101", "0111001", "0000101", "0010001", "0001001", "0010111" };
    private static readonly string[] EanR = { "1110010", "1100110", "1101100", "1000010", "1011100", "1001110", "1010000", "1000100", "1001000", "1110100" };
    private static readonly string[] EanParity = { "LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL" };

    /// <summary>Кодира стойността в избрания вид баркод.</summary>
    public static BarcodePattern Encode(string value, BarcodeSymbology symbology)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        string text = value.Trim();
        return symbology switch
        {
            BarcodeSymbology.Ean13 => EncodeEan13(text),
            BarcodeSymbology.Code128 => EncodeCode128(text),
            BarcodeSymbology.Auto => IsEan13Candidate(text) ? EncodeEan13(text) : EncodeCode128(text),
            _ => throw new DomainException("Не е избран вид баркод."),
        };
    }

    /// <summary>Контролната цифра на EAN-13 за първите 12 цифри.</summary>
    public static int Ean13CheckDigit(string twelveDigits)
    {
        ArgumentNullException.ThrowIfNull(twelveDigits);
        if (twelveDigits.Length != 12 || !twelveDigits.All(char.IsAsciiDigit))
        {
            throw new DomainException("За контролна цифра на EAN-13 са нужни точно 12 цифри.");
        }

        int sum = 0;
        for (int i = 0; i < 12; i++)
        {
            int digit = twelveDigits[i] - '0';
            sum += i % 2 == 0 ? digit : digit * 3;
        }

        return (10 - (sum % 10)) % 10;
    }

    /// <summary>Истина за 13 цифри с вярна контролна цифра или за 12 цифри (контролната се добавя).</summary>
    public static bool IsEan13Candidate(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.All(char.IsAsciiDigit))
        {
            return false;
        }

        return text.Length == 12 || (text.Length == 13 && Ean13CheckDigit(text[..12]) == text[12] - '0');
    }

    public static BarcodePattern EncodeEan13(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.All(char.IsAsciiDigit) || (text.Length != 12 && text.Length != 13))
        {
            throw new DomainException($"„{text}“ не е EAN-13: нужни са 12 или 13 цифри.");
        }

        int check = Ean13CheckDigit(text[..12]);
        if (text.Length == 13 && text[12] - '0' != check)
        {
            throw new DomainException($"Контролната цифра на EAN-13 „{text}“ е грешна (очаква се {check}).");
        }

        string full = text[..12] + (char)('0' + check);
        var modules = new List<bool>(95);
        Append(modules, "101");
        string parity = EanParity[full[0] - '0'];
        for (int i = 1; i <= 6; i++)
        {
            int digit = full[i] - '0';
            Append(modules, parity[i - 1] == 'L' ? EanL[digit] : EanG[digit]);
        }

        Append(modules, "01010");
        for (int i = 7; i <= 12; i++)
        {
            Append(modules, EanR[full[i] - '0']);
        }

        Append(modules, "101");
        return new BarcodePattern(BarcodeSymbology.Ean13, full, modules);
    }

    /// <summary>Code 128: набор C за четен брой цифри (поне 4), иначе набор B (печатни ASCII знаци 32–126).</summary>
    public static BarcodePattern EncodeCode128(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 || text.Length > 80)
        {
            throw new DomainException("Стойността за Code 128 трябва да е от 1 до 80 знака.");
        }

        var values = new List<int>();
        if (text.Length >= 4 && text.Length % 2 == 0 && text.All(char.IsAsciiDigit))
        {
            values.Add(StartC);
            for (int i = 0; i < text.Length; i += 2)
            {
                values.Add(((text[i] - '0') * 10) + (text[i + 1] - '0'));
            }
        }
        else
        {
            values.Add(StartB);
            foreach (char c in text)
            {
                if (c < 32 || c > 126)
                {
                    throw new DomainException($"Знакът „{c}“ не може да се кодира в Code 128. Използвайте латински букви, цифри и знаци.");
                }

                values.Add(c - 32);
            }
        }

        int checksum = values[0];
        for (int i = 1; i < values.Count; i++)
        {
            checksum += values[i] * i;
        }

        values.Add(checksum % 103);
        values.Add(Stop);

        var modules = new List<bool>(values.Count * 11 + 2);
        foreach (int value in values)
        {
            string pattern = Code128Patterns[value];
            for (int i = 0; i < pattern.Length; i++)
            {
                bool bar = i % 2 == 0;
                modules.AddRange(Enumerable.Repeat(bar, pattern[i] - '0'));
            }
        }

        return new BarcodePattern(BarcodeSymbology.Code128, text, modules);
    }

    private static void Append(List<bool> modules, string bits)
    {
        foreach (char bit in bits)
        {
            modules.Add(bit == '1');
        }
    }
}
