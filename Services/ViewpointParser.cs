using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    internal static class ViewpointParser
    {
        private static readonly string[] RequiredCameraNames =
        {
            "X", "Y", "Z", "EyeX", "EyeY", "EyeZ", "Angle"
        };

        public static bool TryParseCamera(string raw, out BcfCamera camera)
        {
            bool transformationApplied;
            return TryParseCamera(raw, null, out camera, out transformationApplied);
        }

        public static bool TryParseCamera(
            string raw,
            string rawSceneTransformation,
            out BcfCamera camera,
            out bool transformationApplied)
        {
            camera = null;
            transformationApplied = false;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            IDictionary<string, double> values;
            if (!TryParseXml(raw, out values) &&
                !TryParseNamedNumbers(raw, out values))
                return false;

            if (!RequiredCameraNames.All(values.ContainsKey))
                return false;

            // В штатном cameraPosition Pilot встречаются ViewX/ViewY/ViewZ.
            // Старые тестовые сериализации могли содержать PivotX/PivotY/PivotZ.
            // Поддерживаем оба варианта, чтобы экспорт не зависел от версии Pilot.
            double targetX;
            double targetY;
            double targetZ;
            var hasTarget =
                TryGetVector(values, "View", out targetX, out targetY, out targetZ) ||
                TryGetVector(values, "Pivot", out targetX, out targetY, out targetZ);

            // Штатное замечание Pilot хранит UpX/UpY/UpZ. Если этот вектор есть,
            // передаём именно его, а не вычисляем новый UpVector без необходимости.
            double upX;
            double upY;
            double upZ;
            var hasUp = TryGetVector(values, "Up", out upX, out upY, out upZ);

            camera = CameraMapper.FromComponents(
                values["X"], values["Y"], values["Z"],
                values["EyeX"], values["EyeY"], values["EyeZ"],
                targetX, targetY, targetZ, hasTarget,
                upX, upY, upZ, hasUp,
                values["Angle"],
                rawSceneTransformation,
                out transformationApplied);
            return camera != null;
        }

        public static bool TryDecodeSnapshot(string raw, out SnapshotPayload payload)
        {
            payload = null;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var text = raw.Trim().Trim('"');
            var marker = text.IndexOf("base64,", StringComparison.OrdinalIgnoreCase);
            if (marker >= 0)
                text = text.Substring(marker + 7);

            byte[] bytes;
            if (TryBase64(text, out bytes) && IsImage(bytes))
            {
                payload = CreatePayload(bytes);
                if (IsUsefulSnapshot(payload))
                    return true;
                payload = null;
            }

            var candidates = Regex.Matches(raw, @"[A-Za-z0-9+/=\r\n]{100,}")
                .Cast<Match>()
                .OrderByDescending(x => x.Length);
            foreach (var candidate in candidates)
            {
                if (TryBase64(candidate.Value, out bytes) && IsImage(bytes))
                {
                    payload = CreatePayload(bytes);
                    if (IsUsefulSnapshot(payload))
                        return true;
                    payload = null;
                }
            }

            return false;
        }

        private static SnapshotPayload CreatePayload(byte[] bytes)
        {
            var jpeg = bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xD8;
            int width;
            int height;
            TryGetImageDimensions(bytes, out width, out height);
            return new SnapshotPayload
            {
                Bytes = bytes,
                FileName = jpeg ? "snapshot.jpg" : "snapshot.png",
                Width = width,
                Height = height
            };
        }

        private static bool IsUsefulSnapshot(SnapshotPayload payload)
        {
            if (payload == null || payload.Bytes == null)
                return false;

            // Атрибут image у штатного bim_viewPoint может содержать только маленькую
            // миниатюру (в тестовой базе Pilot-BIM 26.11 встречалось 40x40). BCFier
            // растягивает такую картинку, поэтому для BCF используем полноценный снимок.
            return payload.Width >= 320 && payload.Height >= 180;
        }

        private static bool TryGetImageDimensions(byte[] bytes, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (bytes == null || bytes.Length < 10)
                return false;

            // PNG: ширина и высота IHDR записаны в big-endian по смещениям 16 и 20.
            if (bytes.Length >= 24 &&
                bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            {
                width = ReadInt32BigEndian(bytes, 16);
                height = ReadInt32BigEndian(bytes, 20);
                return width > 0 && height > 0;
            }

            // JPEG: ищем маркер Start Of Frame, в котором находятся размеры изображения.
            if (bytes[0] == 0xFF && bytes[1] == 0xD8)
            {
                var index = 2;
                while (index + 8 < bytes.Length)
                {
                    if (bytes[index] != 0xFF)
                    {
                        index++;
                        continue;
                    }

                    while (index < bytes.Length && bytes[index] == 0xFF)
                        index++;
                    if (index >= bytes.Length)
                        break;

                    var marker = bytes[index++];
                    if (marker == 0xD8 || marker == 0xD9)
                        continue;
                    if (index + 1 >= bytes.Length)
                        break;

                    var segmentLength = (bytes[index] << 8) | bytes[index + 1];
                    if (segmentLength < 2 || index + segmentLength > bytes.Length)
                        break;

                    if (IsJpegSof(marker) && segmentLength >= 7)
                    {
                        height = (bytes[index + 3] << 8) | bytes[index + 4];
                        width = (bytes[index + 5] << 8) | bytes[index + 6];
                        return width > 0 && height > 0;
                    }

                    index += segmentLength;
                }
            }

            return false;
        }

        private static bool IsJpegSof(byte marker)
        {
            return marker == 0xC0 || marker == 0xC1 || marker == 0xC2 || marker == 0xC3 ||
                   marker == 0xC5 || marker == 0xC6 || marker == 0xC7 ||
                   marker == 0xC9 || marker == 0xCA || marker == 0xCB ||
                   marker == 0xCD || marker == 0xCE || marker == 0xCF;
        }

        private static int ReadInt32BigEndian(byte[] bytes, int offset)
        {
            return (bytes[offset] << 24) |
                   (bytes[offset + 1] << 16) |
                   (bytes[offset + 2] << 8) |
                   bytes[offset + 3];
        }

        private static bool IsImage(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 8)
                return false;

            var png = bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
            var jpeg = bytes[0] == 0xFF && bytes[1] == 0xD8;
            return png || jpeg;
        }

        private static bool TryBase64(string text, out byte[] bytes)
        {
            bytes = null;
            try
            {
                text = Regex.Replace(text, @"\s+", string.Empty);
                bytes = Convert.FromBase64String(text);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryParseXml(string raw, out IDictionary<string, double> values)
        {
            values = NewValues();
            try
            {
                var document = XDocument.Parse(raw);
                foreach (var element in document.Descendants())
                {
                    double number;
                    if (TryDouble(element.Value, out number))
                        values[element.Name.LocalName] = number;
                }

                return RequiredCameraNames.All(values.ContainsKey);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryParseNamedNumbers(string raw, out IDictionary<string, double> values)
        {
            values = NewValues();
            var names = RequiredCameraNames
                .Concat(new[]
                {
                    "ViewX", "ViewY", "ViewZ",
                    "PivotX", "PivotY", "PivotZ",
                    "UpX", "UpY", "UpZ"
                })
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var name in names)
            {
                var match = Regex.Match(
                    raw,
                    @"(?:^|[\s,;{])['""]?" + Regex.Escape(name) + @"['""]?\s*[:=]\s*([-+]?\d+(?:[\.,]\d+)?(?:[eE][-+]?\d+)?)",
                    RegexOptions.IgnoreCase);
                double number;
                if (match.Success && TryDouble(match.Groups[1].Value, out number))
                    values[name] = number;
            }

            return RequiredCameraNames.All(values.ContainsKey);
        }

        private static bool TryGetVector(
            IDictionary<string, double> values,
            string prefix,
            out double x,
            out double y,
            out double z)
        {
            x = 0;
            y = 0;
            z = 0;
            return values.TryGetValue(prefix + "X", out x) &&
                   values.TryGetValue(prefix + "Y", out y) &&
                   values.TryGetValue(prefix + "Z", out z);
        }

        private static Dictionary<string, double> NewValues()
        {
            return new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        }

        private static bool TryDouble(string text, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                   double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
        }
    }

    internal sealed class SnapshotPayload
    {
        public byte[] Bytes { get; set; }
        public string FileName { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }
}
