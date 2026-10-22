using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    /// <summary>
    /// Версионированный отпечаток ИСХОДНОГО BCF при первом импорте.
    /// Отпечаток не является копией текущей карточки Pilot, поэтому повторный импорт
    /// можно сравнивать с реальной базовой версией, а не с локальными правками.
    /// Версия 1.2.9.0 использует снимок ТОЛЬКО для сравнения; запись обновлений запрещена.
    /// </summary>
    internal static class BcfChangeSnapshot
    {
        public const string VersionLine = "BCF Sync Snapshot Version: 2";
        public const string FingerprintsPrefix = "BCF Sync Fingerprints: ";
        public const string TitlePrefix = "BCF Sync Source Title: ";
        public const string CommentIdsPrefix = "BCF Sync Comment GUIDs: ";

        private static readonly string[] FieldNames = {
            "Title", "Description", "Status", "AssignedTo", "Comments", "Selection", "Visibility", "Camera", "Snapshot"
        };

        public static IDictionary<string, string> Create(BcfImportTopic topic)
        {
            var camera = topic.SourceCamera;
            var cameraText = camera == null ? string.Empty : string.Join("|", new[] {
                Number(camera.ViewPointX), Number(camera.ViewPointY), Number(camera.ViewPointZ),
                Number(camera.DirectionX), Number(camera.DirectionY), Number(camera.DirectionZ),
                Number(camera.UpX), Number(camera.UpY), Number(camera.UpZ), Number(camera.FieldOfViewDegrees)
            });
            var comments = topic.Comments
                .Select(x => (x.Id == Guid.Empty ? "" : x.Id.ToString("D")) + "|" +
                             Clean(x.Author) + "|" + Clean(x.Text) + "|" + Date(x.Date))
                .OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var selection = topic.IfcGuids.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var exceptions = topic.HiddenIfcGuids.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var tools = topic.AuthoringToolIds.OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => x.Key + "=" + Clean(x.Value));
            var sourceVisibility = topic.HasSourceVisibility ? "explicit" : "unknown";

            return new Dictionary<string, string>(StringComparer.Ordinal) {
                { "Title", Hash(Clean(topic.Title)) },
                { "Description", Hash(Clean(topic.Description)) },
                { "Status", Hash(Clean(topic.TopicStatus)) },
                { "AssignedTo", Hash(Clean(topic.AssignedTo)) },
                { "Comments", Hash(string.Join("\n", comments)) },
                { "Selection", Hash(string.Join("\n", selection)) },
                { "Visibility", Hash(sourceVisibility + "|" + topic.DefaultVisibility + "|" +
                      string.Join("\n", exceptions) + "|" + string.Join("\n", tools)) },
                { "Camera", Hash(cameraText) },
                { "Snapshot", Hash(topic.Snapshot == null ? new byte[0] : topic.Snapshot) }
            };
        }

        public static string Serialize(BcfImportTopic topic)
        {
            var values = Create(topic);
            return VersionLine + "\r\n" + TitlePrefix + Enc(topic.Title) + "\r\n" +
                   FingerprintsPrefix + string.Join(";", FieldNames.Select(x => x + "=" + values[x])) + "\r\n" +
                   CommentIdsPrefix + string.Join(";", topic.Comments
                       .Where(x => x.Id != Guid.Empty).Select(x => x.Id.ToString("D")).Distinct());
        }

        public static bool TryParseFingerprints(string value, IDictionary<string, string> destination)
        {
            var candidate = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var part in (value ?? string.Empty).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var index = part.IndexOf('=');
                if (index <= 0) return false;
                var key = part.Substring(0, index);
                var hash = part.Substring(index + 1);
                if (!FieldNames.Contains(key) || hash.Length != 64 || hash.Any(x => !Uri.IsHexDigit(x)))
                    return false;
                candidate[key] = hash;
            }
            if (candidate.Count != FieldNames.Length)
                return false;
            destination.Clear();
            foreach (var pair in candidate) destination[pair.Key] = pair.Value;
            return true;
        }

        public static string EncodeTitle(string title) { return Enc(title); }
        public static string DecodeTitle(string encoded)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(encoded.Trim())); }
            catch (FormatException) { return null; }
        }

        public static string TextFingerprint(string value)
        {
            return Hash(Clean(value));
        }

        public static string Clean(string value)
        {
            return (value ?? string.Empty).Replace("\r\n", "\n").Replace("\r", "\n").Trim();
        }

        private static string Date(DateTime value)
        {
            return value == default(DateTime) ? string.Empty : value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
        }

        private static string Number(double value) { return value.ToString("R", CultureInfo.InvariantCulture); }
        private static string Enc(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty)); }
        private static string Hash(string text) { return Hash(Encoding.UTF8.GetBytes(text ?? string.Empty)); }
        private static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", string.Empty).ToLowerInvariant();
        }
    }
}
