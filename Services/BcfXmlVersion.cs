using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace PilotBcfExchange.Services
{
    internal enum BcfXmlVersion { V21, V30 }

    internal static class BcfXmlVersionDetector
    {
        public static BcfXmlVersion Detect(ZipArchive archive)
        {
            var entry = archive.Entries.FirstOrDefault(e =>
                string.Equals(e.FullName.TrimStart('/'), "bcf.version", StringComparison.OrdinalIgnoreCase));
            if (entry == null)
                throw new InvalidDataException("В архиве не найден bcf.version. Поддерживаются BCF XML 2.1 и 3.0.");
            using (var stream = entry.Open())
            {
                var doc = XDocument.Load(stream);
                var version = doc.Root == null ? "" : (string)doc.Root.Attribute("VersionId");
                if (version == "2.1") return BcfXmlVersion.V21;
                if (version == "3.0") return BcfXmlVersion.V30;
                throw new NotSupportedException("BCF XML " + (version ?? "неизвестной версии") +
                    ": поддерживаются только 2.1 и 3.0. Файл не изменён.");
            }
        }
    }
}
