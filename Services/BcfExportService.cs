using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Ascon.Pilot.Bim.SDK.ModelStorage;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    internal sealed class BcfExportService
    {
        // Резервный механизм PilotFocus сохранён в коде, но по умолчанию отключён.
        // Основной сценарий — стандартная BCF PerspectiveCamera, сформированная в Pilot.
        // Для временного возврата старого поведения достаточно изменить значение на true.
        private static readonly bool EnablePilotFocusFallback = false;

        private readonly IModelStorage _modelStorage;
        private readonly DateTime _modelVersion;

        public BcfExportService(IModelStorage modelStorage, DateTime modelVersion)
        {
            _modelStorage = modelStorage;
            _modelVersion = modelVersion;
        }

        public BcfExportResult Export(
            string filePath,
            Guid projectId,
            string projectName,
            IEnumerable<PilotIssueData> issues,
            IDictionary<Guid, byte[]> focusedSnapshots,
            byte[] currentSnapshot)
        {
            var result = new BcfExportResult();
            var selectedIssues = issues.ToList();
            var resolver = new IfcGuidResolver(_modelStorage, _modelVersion);

            if (File.Exists(filePath))
                File.Delete(filePath);

            using (var archive = ZipFile.Open(filePath, ZipArchiveMode.Create))
            {
                AddXml(archive, "bcf.version", CreateVersionDocument());
                AddXml(archive, "project.bcfp", CreateProjectDocument(projectId, projectName));

                for (var index = 0; index < selectedIssues.Count; index++)
                {
                    var issue = selectedIssues[index];
                    var topicGuid = issue.SourceBcfTopicGuid != Guid.Empty ? issue.SourceBcfTopicGuid : issue.Id;
                    // Имя папки в BCF 2.1 должно совпадать с идентификатором Topic.
                    var topicFolder = topicGuid.ToString("D").ToLowerInvariant();
                    var viewPointId = Guid.NewGuid();
                    var ifcGuids = issue.OriginalSelectionIfcGuids
                        .Where(IfcGuidConverter.IsIfcGuid).Distinct().ToList();

                    // Для импортированного Topic с сохранённым BCF Selection нельзя повторно
                    // подменять IFC GUID результатом разрешения внутреннего объекта Pilot.
                    if (ifcGuids.Count == 0)
                    {
                        ifcGuids = issue.DirectIfcGuids.Where(IfcGuidConverter.IsIfcGuid).Distinct().ToList();
                        foreach (var elementId in issue.PilotElementIds)
                        {
                            var ifcGuid = resolver.Resolve(elementId, result.Warnings);
                            if (!string.IsNullOrWhiteSpace(ifcGuid) && !ifcGuids.Contains(ifcGuid))
                                ifcGuids.Add(ifcGuid);
                        }
                    }

                    if (issue.OriginalSelectionIfcGuids.Count > 0)
                        result.PreservedSourceSelections++;
                    if (issue.HiddenIfcGuids.Count > 0)
                        result.VisibilityExceptionsTopics++;

                    if (ifcGuids.Count == 0)
                        result.Warnings.Add("Замечание «" + issue.Title + "» экспортировано без привязки к объекту модели.");
                    if (issue.SourceBcfTopicGuid != Guid.Empty && !issue.HasSourceBcfVisibility)
                        result.Warnings.Add("«" + issue.Title + "»: исходные BCF-параметры видимости неизвестны (замечание импортировано старой версией). Исключения не восстанавливаются автоматически.");

                    // Основной сценарий 1.2.6: передаём штатную камеру замечания Pilot
                    // как стандартную BCF PerspectiveCamera. Для замечаний внутри части модели
                    // камера предварительно переводится из координат консолидированной сцены
                    // в локальные координаты bim_modelPart через обратную bim_transformation.
                    BcfCamera camera = null;
                    var focusSelectionFallback = false;

                    if (!string.IsNullOrWhiteSpace(issue.RawCameraPosition))
                    {
                        BcfCamera parsedCamera;
                        bool parsedTransformationApplied;
                        if (ViewpointParser.TryParseCamera(
                            issue.RawCameraPosition,
                            issue.RawModelPartTransformation,
                            out parsedCamera,
                            out parsedTransformationApplied))
                        {
                            // Если у части модели есть transform, используем камеру только после
                            // успешного преобразования. Сценовые координаты Pilot нельзя напрямую
                            // записывать в BCF для Renga.
                            if (string.IsNullOrWhiteSpace(issue.RawModelPartTransformation) ||
                                parsedTransformationApplied)
                            {
                                camera = parsedCamera;
                                result.StandardCameraTopics++;
                            }
                            else
                            {
                                result.Warnings.Add(
                                    "Для замечания «" + issue.Title + "» не удалось преобразовать " +
                                    "камеру через bim_transformation. Резервный PilotFocus сохранён в коде, но сейчас отключён.");
                            }
                        }
                    }

                    // Код PilotFocus не удаляем: он остаётся резервным механизмом для диагностики
                    // и возможного возврата к старому поведению. В штатном режиме он отключён,
                    // потому что проверка показала корректную работу стандартной BCF PerspectiveCamera
                    // даже в оригинальном BCFier for Renga.
                    if (EnablePilotFocusFallback && camera == null && ifcGuids.Count > 0)
                    {
                        focusSelectionFallback = true;
                        result.FocusByObjectTopics++;
                    }

                    if (camera == null && !focusSelectionFallback)
                    {
                        result.Warnings.Add(
                            "Для замечания «" + issue.Title + "» не удалось сформировать стандартную BCF-камеру. " +
                            (ifcGuids.Count == 0
                                ? "Связанный IFC-объект также не найден."
                                : "Резервный PilotFocus сохранён в коде, но сейчас отключён."));
                    }

                    SnapshotPayload snapshot = null;
                    byte[] focusedSnapshot;
                    if (issue.SourceBcfTopicGuid != Guid.Empty &&
                        ViewpointParser.TryDecodeSnapshot(issue.RawSnapshot, out snapshot))
                    {
                        // При круговом обмене используем исходный Snapshot, согласованный
                        // с камерой Renga, а не новый снимок после FitToView.
                    }
                    else if (focusedSnapshots != null &&
                        focusedSnapshots.TryGetValue(issue.Id, out focusedSnapshot) &&
                        focusedSnapshot != null &&
                        focusedSnapshot.Length > 0)
                    {
                        // Для каждого замечания используем отдельный снимок, сделанный после
                        // временного выбора и приближения связанного BIM-объекта в Pilot.
                        snapshot = new SnapshotPayload
                        {
                            Bytes = focusedSnapshot,
                            FileName = IsJpeg(focusedSnapshot) ? "snapshot.jpg" : "snapshot.png",
                            Width = 960,
                            Height = 540
                        };
                        result.FocusedSnapshotTopics++;
                    }
                    else if (!ViewpointParser.TryDecodeSnapshot(issue.RawSnapshot, out snapshot))
                    {
                        if (currentSnapshot != null)
                        {
                            snapshot = new SnapshotPayload
                            {
                                Bytes = currentSnapshot,
                                FileName = IsJpeg(currentSnapshot) ? "snapshot.jpg" : "snapshot.png"
                            };
                            result.SceneSnapshotFallbackTopics++;
                        }
                        else
                        {
                            result.Warnings.Add("Замечание «" + issue.Title + "» экспортировано без снимка.");
                        }
                    }

                    AddXml(
                        archive,
                        topicFolder + "/markup.bcf",
                        CreateMarkupDocument(issue, index, viewPointId, snapshot == null ? null : snapshot.FileName));
                    AddXml(
                        archive,
                        topicFolder + "/viewpoint.bcfv",
                        CreateViewpointDocument(ifcGuids, issue.HiddenIfcGuids,
                            issue.SourceAuthoringToolIds,
                            issue.HasSourceBcfVisibility ? issue.SourceDefaultVisibility : true,
                            camera, focusSelectionFallback));

                    if (snapshot != null && snapshot.Bytes != null)
                        AddBytes(archive, topicFolder + "/" + snapshot.FileName, snapshot.Bytes);

                    result.ExportedTopics++;
                    result.ExportedComments += issue.Comments.Count;
                    result.LinkedComponents += ifcGuids.Count;
                }
            }

            return result;
        }

        private static XDocument CreateVersionDocument()
        {
            return new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                AddSchemaNamespaces(new XElement("Version",
                    new XAttribute("VersionId", "2.1"),
                    new XElement("DetailedVersion", "2.1"))));
        }

        private static XDocument CreateProjectDocument(Guid projectId, string projectName)
        {
            return new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                AddSchemaNamespaces(new XElement("ProjectExtension",
                    new XElement("Project",
                        new XAttribute("ProjectId", projectId.ToString("D")),
                        new XElement("Name", string.IsNullOrWhiteSpace(projectName) ? "Pilot BIM model" : projectName)),
                    new XElement("ExtensionSchema"))));
        }

        private static XDocument CreateMarkupDocument(PilotIssueData issue, int index, Guid viewPointId, string snapshotFileName)
        {
            var now = DateTime.Now;
            var root = new XElement("Markup",
                new XElement("Header",
                    new XElement("File",
                        new XElement("Date", DateText(now)))));

            var topicGuid = issue.SourceBcfTopicGuid != Guid.Empty ? issue.SourceBcfTopicGuid : issue.Id;
            var topic = new XElement("Topic", new XAttribute("Guid", topicGuid.ToString("D")));
            if (!string.IsNullOrWhiteSpace(issue.TypeTitle))
                topic.Add(new XAttribute("TopicType", issue.TypeTitle));
            if (!string.IsNullOrWhiteSpace(issue.Status))
                topic.Add(new XAttribute("TopicStatus", issue.Status));

            topic.Add(new XElement("Title", issue.Title ?? "Замечание"));
            topic.Add(new XElement("Index", index));
            topic.Add(new XElement("CreationDate", DateText(issue.CreationDate)));
            if (!string.IsNullOrWhiteSpace(issue.CreationAuthor))
                topic.Add(new XElement("CreationAuthor", issue.CreationAuthor));
            if (!string.IsNullOrWhiteSpace(issue.AssignedTo))
                topic.Add(new XElement("AssignedTo", issue.AssignedTo));
            if (!string.IsNullOrWhiteSpace(issue.Description))
                topic.Add(new XElement("Description", issue.Description));
            root.Add(topic);

            for (var commentIndex = 0; commentIndex < issue.Comments.Count; commentIndex++)
            {
                var comment = issue.Comments[commentIndex];
                var commentElement = new XElement("Comment",
                    new XAttribute("Guid", comment.Id == Guid.Empty ? Guid.NewGuid().ToString("D") : comment.Id.ToString("D")),
                    new XElement("Date", DateText(comment.Date)),
                    new XElement("Author", comment.Author ?? string.Empty),
                    new XElement("Comment", comment.Text ?? string.Empty));

                if (commentIndex == 0)
                    commentElement.Add(new XElement("Viewpoint", new XAttribute("Guid", viewPointId.ToString("D"))));
                root.Add(commentElement);
            }

            var viewpoints = new XElement("Viewpoints",
                new XAttribute("Guid", viewPointId.ToString("D")),
                new XElement("Viewpoint", "viewpoint.bcfv"));
            if (!string.IsNullOrWhiteSpace(snapshotFileName))
                viewpoints.Add(new XElement("Snapshot", snapshotFileName));
            viewpoints.Add(new XElement("Index", 0));
            root.Add(viewpoints);

            return new XDocument(new XDeclaration("1.0", "utf-8", null), AddSchemaNamespaces(root));
        }

        private static XDocument CreateViewpointDocument(
            IEnumerable<string> ifcGuids,
            IEnumerable<string> hiddenIfcGuids,
            IDictionary<string, string> originalAuthoringToolIds,
            bool defaultVisibility,
            BcfCamera camera,
            bool focusSelectionFallback)
        {
            var selection = new XElement("Selection");
            foreach (var ifcGuid in ifcGuids.Distinct())
            {
                var component = new XElement("Component", new XAttribute("IfcGuid", ifcGuid));
                component.Add(new XElement("OriginatingSystem", "Pilot-BIM"));
                string sourceAuthoringId;
                if (originalAuthoringToolIds.TryGetValue(ifcGuid, out sourceAuthoringId))
                    component.Add(new XElement("AuthoringToolId", sourceAuthoringId));
                else if (focusSelectionFallback)
                    component.Add(new XElement("AuthoringToolId", "PilotBcfExchange:FocusSelection"));
                selection.Add(component);
            }

            var exceptions = new XElement("Exceptions");
            foreach (var hiddenGuid in hiddenIfcGuids.Where(IfcGuidConverter.IsIfcGuid).Distinct())
            {
                var exception = new XElement("Component", new XAttribute("IfcGuid", hiddenGuid));
                string sourceAuthoringId;
                if (originalAuthoringToolIds.TryGetValue(hiddenGuid, out sourceAuthoringId))
                    exception.Add(new XElement("AuthoringToolId", sourceAuthoringId));
                exceptions.Add(exception);
            }

            var root = new XElement("VisualizationInfo",
                new XElement("Components",
                    selection,
                    new XElement("Visibility",
                        new XAttribute("DefaultVisibility", defaultVisibility ? "true" : "false"),
                        exceptions)));

            if (camera != null)
            {
                root.Add(new XElement("PerspectiveCamera",
                    VectorElement("CameraViewPoint", camera.ViewPointX, camera.ViewPointY, camera.ViewPointZ),
                    VectorElement("CameraDirection", camera.DirectionX, camera.DirectionY, camera.DirectionZ),
                    VectorElement("CameraUpVector", camera.UpX, camera.UpY, camera.UpZ),
                    new XElement("FieldOfView", Number(camera.FieldOfViewDegrees))));
            }

            return new XDocument(new XDeclaration("1.0", "utf-8", null), AddSchemaNamespaces(root));
        }

        private static XElement AddSchemaNamespaces(XElement element)
        {
            element.Add(
                new XAttribute(XNamespace.Xmlns + "xsd", "http://www.w3.org/2001/XMLSchema"),
                new XAttribute(XNamespace.Xmlns + "xsi", "http://www.w3.org/2001/XMLSchema-instance"));
            return element;
        }

        private static XElement VectorElement(string name, double x, double y, double z)
        {
            return new XElement(name,
                new XElement("X", Number(x)),
                new XElement("Y", Number(y)),
                new XElement("Z", Number(z)));
        }

        private static string Number(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string DateText(DateTime value)
        {
            if (value == default(DateTime))
                value = DateTime.Now;
            return value.ToString("o", CultureInfo.InvariantCulture);
        }

        private static bool IsJpeg(byte[] bytes)
        {
            return bytes != null && bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xD8;
        }

        private static void AddXml(ZipArchive archive, string path, XDocument document)
        {
            var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
            using (var stream = entry.Open())
            using (var writer = XmlWriter.Create(stream, new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false),
                Indent = true,
                OmitXmlDeclaration = false
            }))
            {
                document.Save(writer);
            }
        }

        private static void AddBytes(ZipArchive archive, string path, byte[] bytes)
        {
            var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
            using (var stream = entry.Open())
                stream.Write(bytes, 0, bytes.Length);
        }
    }

    internal sealed class BcfExportResult
    {
        public BcfExportResult()
        {
            Warnings = new List<string>();
        }

        public int ExportedTopics { get; set; }
        public int ExportedComments { get; set; }
        public int LinkedComponents { get; set; }
        public int StandardCameraTopics { get; set; }
        public int FocusByObjectTopics { get; set; }
        public int PreservedSourceSelections { get; set; }
        public int VisibilityExceptionsTopics { get; set; }
        public int FocusedSnapshotTopics { get; set; }
        public int SceneSnapshotFallbackTopics { get; set; }
        public IList<string> Warnings { get; }
    }
}
