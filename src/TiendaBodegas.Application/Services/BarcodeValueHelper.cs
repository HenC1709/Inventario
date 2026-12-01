using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Validates, normalizes, and formats Code 128 and GS1 EAN-13 barcode values including Modulo-10 check digits
/// and deterministic GS1 restricted-circulation (prefix <c>20</c>) internal EAN-13 codes for alphanumeric SKUs.
/// </summary>
public static class BarcodeValueHelper
{
    /// <summary>Maximum character count allowed for Code 128 shelf labels to preserve scan density.</summary>
    public const int MaxCode128Length = 48;

    /// <summary>
    /// Computes the GS1 Modulo-10 check digit for a 12-digit EAN-13 payload.
    /// </summary>
    public static int CalculateEan13CheckDigit(string twelveDigits)
    {
        if (string.IsNullOrEmpty(twelveDigits) || twelveDigits.Length != 12 || !twelveDigits.All(char.IsAsciiDigit))
            throw new ArgumentException("Se requieren exactamente 12 dígitos numéricos para calcular el dígito de control EAN-13.", nameof(twelveDigits));

        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            var digit = twelveDigits[i] - '0';
            sum += (i % 2 == 0) ? digit : digit * 3;
        }

        return (10 - (sum % 10)) % 10;
    }

    /// <summary>
    /// Validates and normalizes an EAN-13 input (12 digits auto-completes check digit; 13 digits validates check digit).
    /// </summary>
    public static bool TryNormalizeEan13(string? rawInput, out string normalizedEan13, out string? errorMessage)
    {
        normalizedEan13 = string.Empty;
        var compact = (rawInput ?? string.Empty).Trim().Replace("-", string.Empty).Replace(" ", string.Empty);

        if (string.IsNullOrEmpty(compact))
        {
            errorMessage = "Ingrese un código numérico de 12 o 13 dígitos para EAN-13.";
            return false;
        }

        if (!compact.All(char.IsAsciiDigit))
        {
            errorMessage = "EAN-13 solo admite dígitos del 0 al 9 (12 dígitos para calcular control o 13 dígitos completos).";
            return false;
        }

        if (compact.Length == 12)
        {
            var checkDigit = CalculateEan13CheckDigit(compact);
            normalizedEan13 = compact + checkDigit.ToString(CultureInfo.InvariantCulture);
            errorMessage = null;
            return true;
        }

        if (compact.Length == 13)
        {
            var expected = CalculateEan13CheckDigit(compact[..12]);
            var actual = compact[12] - '0';
            if (actual != expected)
            {
                errorMessage = $"El dígito de control EAN-13 no coincide (se esperaba {expected} en lugar de {actual}).";
                return false;
            }

            normalizedEan13 = compact;
            errorMessage = null;
            return true;
        }

        errorMessage = "EAN-13 requiere exactamente 12 o 13 dígitos numéricos.";
        return false;
    }

    /// <summary>
    /// Derives a deterministic, valid GS1 internal-use EAN-13 (prefix <c>20</c>) for products whose SKU is alphanumeric.
    /// </summary>
    public static string DeriveInternalEan13(int productId, string sku)
    {
        var normalizedSku = (sku ?? string.Empty).Trim().ToUpperInvariant();
        var idBlock = Math.Abs(productId) % 10_000;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{productId}|{normalizedSku}"));
        var numericHash = BitConverter.ToUInt32(hash, 0) % 1_000_000u;

        var twelveDigits = $"20{idBlock:D4}{numericHash:D6}";
        var checkDigit = CalculateEan13CheckDigit(twelveDigits);
        return twelveDigits + checkDigit.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Validates a Code 128 value for printable ASCII characters and scannable label length.
    /// </summary>
    public static bool TryValidateCode128(string? rawInput, out string normalizedValue, out string? errorMessage)
    {
        normalizedValue = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(normalizedValue))
        {
            errorMessage = "Ingrese el código SKU o texto para generar el código de barras Code 128.";
            return false;
        }

        if (normalizedValue.Length > MaxCode128Length)
        {
            errorMessage = $"Code 128 admite hasta {MaxCode128Length} caracteres para mantener una lectura nítida en etiquetas.";
            return false;
        }

        foreach (var ch in normalizedValue)
        {
            if (ch < 32 || ch > 126)
            {
                errorMessage = "Code 128 solo admite letras sin tildes, números y símbolos ASCII estándar.";
                return false;
            }
        }

        errorMessage = null;
        return true;
    }

    /// <summary>
    /// Formats an encoded barcode value for human-readable display under the bars.
    /// </summary>
    public static string FormatHumanReadable(BarcodeSymbology symbology, string encodedValue)
    {
        if (symbology == BarcodeSymbology.Ean13 && encodedValue.Length == 13)
            return $"{encodedValue[0]} {encodedValue[1..7]} {encodedValue[7..13]}";

        return encodedValue;
    }

    /// <summary>
    /// Returns the human-friendly Spanish/standard label for a <see cref="BarcodeSymbology"/>.
    /// </summary>
    public static string GetSymbologyLabel(BarcodeSymbology symbology) => symbology switch
    {
        BarcodeSymbology.Ean13 => "EAN-13",
        _ => "Code 128"
    };
}
