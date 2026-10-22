using System;
using System.Globalization;
using System.Numerics;

namespace PilotBcfExchange.Services
{
    internal static class IfcGuidConverter
    {
        private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$";

        public static string FromGuid(Guid guid)
        {
            // IFC GUID кодирует 128 бит UUID в 22 символа. Используем строковое
            // представление Guid, чтобы исключить внутренний little-endian порядок .NET.
            var hexadecimal = "0" + guid.ToString("N");
            var value = BigInteger.Parse(hexadecimal, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            var result = new char[22];

            for (var index = result.Length - 1; index >= 0; index--)
            {
                BigInteger remainder;
                value = BigInteger.DivRem(value, 64, out remainder);
                result[index] = Alphabet[(int)remainder];
            }

            return new string(result);
        }


        public static Guid ToGuid(string ifcGuid)
        {
            if (!IsIfcGuid(ifcGuid))
                return Guid.Empty;

            BigInteger value = BigInteger.Zero;
            foreach (var character in ifcGuid)
            {
                var digit = Alphabet.IndexOf(character);
                if (digit < 0)
                    return Guid.Empty;
                value = value * 64 + digit;
            }

            var hexadecimal = value.ToString("x32", CultureInfo.InvariantCulture);
            if (hexadecimal.Length > 32)
                hexadecimal = hexadecimal.Substring(hexadecimal.Length - 32);
            hexadecimal = hexadecimal.PadLeft(32, '0');

            Guid result;
            return Guid.TryParseExact(hexadecimal, "N", out result) ? result : Guid.Empty;
        }

        public static bool IsIfcGuid(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length != 22 || value[0] < '0' || value[0] > '3')
                return false;

            foreach (var character in value)
            {
                if (Alphabet.IndexOf(character) < 0)
                    return false;
            }

            return true;
        }
    }
}
