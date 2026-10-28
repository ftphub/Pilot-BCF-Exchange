using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    internal sealed class BcfImportReader
    {
        public IList<BcfImportTopic> Read(string filePath)
        {
            var result = new List<BcfImportTopic>();
            using (var archive = ZipFile.OpenRead(filePath))
            {
                var format = BcfXmlVersionDetector.Detect(archive);
                var markupEntries = archive.Entries
                    .Where(x => x.FullName.EndsWith("markup.bcf", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(x => x.FullName)
                    .ToList();

                foreach (var markupEntry in markupEntries)
                {
                    var folder = GetFolder(markupEntry.FullName);
                    var markup = LoadXml(markupEntry);
                    var topicElement = Descendants(markup, "Topic").FirstOrDefault();
                    if (topicElement == null)
                        continue;

                    var topic = new BcfImportTopic();
                    topic.SourceFormatVersion = format == BcfXmlVersion.V30 ? "3.0" : "2.1";
                    topic.SourceFolder = folder;
                    topic.TopicGuid = ParseGuid((string)topicElement.Attribute("Guid"));
                    topic.TopicType = Attribute(topicElement, "TopicType");
                    topic.TopicStatus = Attribute(topicElement, "TopicStatus");
                    topic.Title = ElementValue(topicElement, "Title");
                    topic.Description = ElementValue(topicElement, "Description");
                    topic.CreationAuthor = ElementValue(topicElement, "CreationAuthor");
                    topic.CreationDate = ParseDate(ElementValue(topicElement, "CreationDate"));
                    topic.AssignedTo = ElementValue(topicElement, "AssignedTo");

                    foreach (var commentElement in Descendants(markup, "Comment"))
                    {
                        var comment = new BcfImportComment();
                        comment.Id = ParseGuid((string)commentElement.Attribute("Guid"));
                        comment.Date = ParseDate(ElementValue(commentElement, "Date"));
                        comment.Author = ElementValue(commentElement, "Author");
                        comment.Text = ElementValue(commentElement, "Comment");
                        if (!string.IsNullOrWhiteSpace(comment.Text))
                            topic.Comments.Add(comment);
                    }

                    // BCF 2.1: Markup/Viewpoints (one per viewpoint)
                    // BCF 3.0: Markup/Topic/Viewpoints/ViewPoint (nested collection)
                    var viewRefs = format == BcfXmlVersion.V30
                        ? markup.Descendants().Where(x => x.Name.LocalName == "ViewPoint").ToList()
                        : Descendants(markup, "Viewpoints").ToList();
                    topic.SourceViewpointCount = viewRefs.Count;
                    var viewpointName = viewRefs.Select(x => ElementValue(x, "Viewpoint"))
                        .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
                    if (string.IsNullOrWhiteSpace(viewpointName) && format == BcfXmlVersion.V21)
                        viewpointName = "viewpoint.bcfv";

                    var viewpointEntry = FindEntry(archive, Combine(folder, viewpointName));
                    if (viewpointEntry != null)
                    {
                        var viewpoint = LoadXml(viewpointEntry);
                        var components = Descendants(viewpoint, "Components").FirstOrDefault();
                        var selection = components == null ? null : components.Elements()
                            .FirstOrDefault(x => x.Name.LocalName == "Selection");
                        if (selection != null)
                        {
                            foreach (var component in selection.Elements().Where(x => x.Name.LocalName == "Component"))
                            {
                                var ifcGuid = Attribute(component, "IfcGuid");
                                if (IfcGuidConverter.IsIfcGuid(ifcGuid))
                                {
                                    if (!topic.IfcGuids.Contains(ifcGuid))
                                        topic.IfcGuids.Add(ifcGuid);
                                    var authoringToolId = ElementValue(component, "AuthoringToolId");
                                    if (!string.IsNullOrWhiteSpace(authoringToolId))
                                        topic.AuthoringToolIds[ifcGuid] = authoringToolId;
                                }
                            }
                        }

                        var visibility = components == null ? null : components.Elements()
                            .FirstOrDefault(x => x.Name.LocalName == "Visibility");
                        if (visibility != null)
                        {
                            topic.HasSourceVisibility = true;
                            bool visible;
                            if (bool.TryParse(Attribute(visibility, "DefaultVisibility"), out visible))
                                topic.DefaultVisibility = visible;

                            var exceptions = visibility.Elements()
                                .FirstOrDefault(x => x.Name.LocalName == "Exceptions");
                            if (exceptions != null)
                            {
                                foreach (var component in exceptions.Elements().Where(x => x.Name.LocalName == "Component"))
                                {
                                    var ifcGuid = Attribute(component, "IfcGuid");
                                    if (IfcGuidConverter.IsIfcGuid(ifcGuid))
                                    {
                                        if (!topic.HiddenIfcGuids.Contains(ifcGuid))
                                            topic.HiddenIfcGuids.Add(ifcGuid);
                                        var authoringToolId = ElementValue(component, "AuthoringToolId");
                                        if (!string.IsNullOrWhiteSpace(authoringToolId))
                                            topic.AuthoringToolIds[ifcGuid] = authoringToolId;
                                    }
                                }
                            }
                        }

                        // Сохраняем штатную BCF PerspectiveCamera. При импорте в Pilot
                        // она имеет приоритет перед FitToView, чтобы исходный ракурс Renga
                        // не терялся и не заменялся автоматически выбранной стороной объекта.
                        topic.SourceCamera = ReadPerspectiveCamera(viewpoint);
                        if (topic.SourceCamera == null &&
                            Descendants(viewpoint, "OrthogonalCamera").Any())
                            topic.HasUnsupportedOrthogonalCamera = true;
                    }

                    var snapshotName = viewRefs
                        .Select(x => ElementValue(x, "Snapshot"))
                        .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
                    if (!string.IsNullOrWhiteSpace(snapshotName))
                    {
                        var snapshotEntry = FindEntry(archive, Combine(folder, snapshotName));
                        if (snapshotEntry != null)
                            topic.Snapshot = ReadBytes(snapshotEntry);
                    }

                    if (topic.TopicGuid == Guid.Empty)
                        topic.TopicGuid = Guid.NewGuid();
                    if (string.IsNullOrWhiteSpace(topic.Title))
                        topic.Title = "BCF замечание";

                    result.Add(topic);
                }
            }

            return result;
        }

        private static BcfCamera ReadPerspectiveCamera(XDocument viewpoint)
        {
            var cameraElement = Descendants(viewpoint, "PerspectiveCamera").FirstOrDefault();
            if (cameraElement == null)
                return null;

            var viewPoint = cameraElement.Elements()
                .FirstOrDefault(element => element.Name.LocalName.Equals(
                    "CameraViewPoint",
                    StringComparison.OrdinalIgnoreCase));

            var direction = cameraElement.Elements()
                .FirstOrDefault(element => element.Name.LocalName.Equals(
                    "CameraDirection",
                    StringComparison.OrdinalIgnoreCase));

            var up = cameraElement.Elements()
                .FirstOrDefault(element => element.Name.LocalName.Equals(
                    "CameraUpVector",
                    StringComparison.OrdinalIgnoreCase));

            if (viewPoint == null || direction == null || up == null)
                return null;

            double cameraX;
            double cameraY;
            double cameraZ;
            double directionX;
            double directionY;
            double directionZ;
            double upX;
            double upY;
            double upZ;
            double fieldOfView;

            if (!TryDouble(ElementValue(viewPoint, "X"), out cameraX) ||
                !TryDouble(ElementValue(viewPoint, "Y"), out cameraY) ||
                !TryDouble(ElementValue(viewPoint, "Z"), out cameraZ) ||
                !TryDouble(ElementValue(direction, "X"), out directionX) ||
                !TryDouble(ElementValue(direction, "Y"), out directionY) ||
                !TryDouble(ElementValue(direction, "Z"), out directionZ) ||
                !TryDouble(ElementValue(up, "X"), out upX) ||
                !TryDouble(ElementValue(up, "Y"), out upY) ||
                !TryDouble(ElementValue(up, "Z"), out upZ))
            {
                return null;
            }

            if (!TryDouble(ElementValue(cameraElement, "FieldOfView"), out fieldOfView))
                fieldOfView = 45.0;

            var directionLength = Math.Sqrt(
                directionX * directionX +
                directionY * directionY +
                directionZ * directionZ);

            var upLength = Math.Sqrt(
                upX * upX +
                upY * upY +
                upZ * upZ);

            if (directionLength < 0.000001 || upLength < 0.000001)
                return null;

            return new BcfCamera
            {
                ViewPointX = cameraX,
                ViewPointY = cameraY,
                ViewPointZ = cameraZ,

                DirectionX = directionX / directionLength,
                DirectionY = directionY / directionLength,
                DirectionZ = directionZ / directionLength,

                UpX = upX / upLength,
                UpY = upY / upLength,
                UpZ = upZ / upLength,

                FieldOfViewDegrees = fieldOfView
            };
        }

        private static bool TryDouble(string value, out double result)
        {
            return double.TryParse(
                value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out result);
        }

        private static string GetFolder(string path)
        {
            var index = path.LastIndexOf('/');
            return index < 0 ? string.Empty : path.Substring(0, index);
        }

        private static string Combine(string folder, string file)
        {
            file = (file ?? string.Empty).Replace('\\', '/').TrimStart('/');
            return string.IsNullOrWhiteSpace(folder) ? file : folder.TrimEnd('/') + "/" + file;
        }

        private static ZipArchiveEntry FindEntry(ZipArchive archive, string path)
        {
            return archive.Entries.FirstOrDefault(x => string.Equals(x.FullName, path, StringComparison.OrdinalIgnoreCase));
        }

        private static XDocument LoadXml(ZipArchiveEntry entry)
        {
            using (var stream = entry.Open())
                return XDocument.Load(stream);
        }

        private static byte[] ReadBytes(ZipArchiveEntry entry)
        {
            using (var stream = entry.Open())
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }

        private static IEnumerable<XElement> Descendants(XContainer container, string localName)
        {
            return container.Descendants().Where(x => x.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase));
        }

        private static string ElementValue(XElement parent, string localName)
        {
            var element = parent.Elements().FirstOrDefault(x => x.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase));
            return element == null ? string.Empty : element.Value;
        }

        private static string Attribute(XElement element, string localName)
        {
            var attribute = element.Attributes().FirstOrDefault(x => x.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase));
            return attribute == null ? string.Empty : attribute.Value;
        }

        private static Guid ParseGuid(string value)
        {
            Guid result;
            return Guid.TryParse(value, out result) ? result : Guid.Empty;
        }

        private static DateTime ParseDate(string value)
        {
            DateTime result;
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out result))
                return result;
            if (DateTime.TryParse(value, out result))
                return result;
            return DateTime.Now;
        }
    }
}
