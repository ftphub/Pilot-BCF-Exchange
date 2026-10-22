using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Ascon.Pilot.SDK;
using PilotBcfExchange.Models;
using PilotBcfExchange.Infrastructure;

namespace PilotBcfExchange.Services
{
    internal sealed class RemarkDiagnosticService
    {
        private readonly ObjectLoader _loader;

        public RemarkDiagnosticService(IObjectsRepository repository)
        {
            _loader = new ObjectLoader(repository);
        }

        public async Task<string> BuildAsync(IEnumerable<Guid> remarkIds)
        {
            var ids = (remarkIds ?? Enumerable.Empty<Guid>()).Where(x => x != Guid.Empty).Distinct().ToList();
            var sb = new StringBuilder();
            sb.AppendLine("Pilot BCF Exchange remark diagnostics");
            sb.AppendLine("Generated: " + DateTime.Now.ToString("O"));
            sb.AppendLine("Developer: kartashov_ma");
            sb.AppendLine();

            foreach (var id in ids)
            {
                try
                {
                    var obj = await _loader.LoadAsync(id).ConfigureAwait(false);
                    AppendObject(sb, "REMARK", obj);

                    if (obj.Children != null && obj.Children.Count > 0)
                    {
                        foreach (var childId in obj.Children)
                        {
                            try
                            {
                                var child = await _loader.LoadAsync(childId).ConfigureAwait(false);
                                AppendObject(sb, "CHILD", child);
                            }
                            catch (Exception ex)
                            {
                                sb.AppendLine("CHILD " + childId + " LOAD ERROR: " + ex.Message);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine("REMARK " + id + " LOAD ERROR: " + ex);
                }

                sb.AppendLine(new string('=', 100));
            }

            return sb.ToString();
        }

        public static string FormatBcfMetadata(IEnumerable<PilotIssueData> issues)
        {
            var sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine("[BCF EXCHANGE — DECODED METADATA]");
            foreach (var issue in issues ?? Enumerable.Empty<PilotIssueData>())
            {
                sb.AppendLine("Remark: " + issue.Title);
                sb.AppendLine("Pilot Issue GUID: " + issue.Id.ToString("D"));
                sb.AppendLine("BCF Topic GUID: " + (issue.SourceBcfTopicGuid == Guid.Empty
                    ? "<native Pilot issue>" : issue.SourceBcfTopicGuid.ToString("D")));
                sb.AppendLine("Storage: " + (issue.MetadataStorageLocation ?? "<none>"));
                sb.AppendLine("BCF Selected IFC GUIDs: " + string.Join(";", issue.OriginalSelectionIfcGuids));
                sb.AppendLine("BCF Visibility Exceptions: " + string.Join(";", issue.HiddenIfcGuids));
                sb.AppendLine("BCF Default Visibility: " + (issue.HasSourceBcfVisibility
                    ? issue.SourceDefaultVisibility.ToString() : "<not stored>"));
                sb.AppendLine("BCF AuthoringToolIds:");
                foreach (var pair in issue.SourceAuthoringToolIds)
                    sb.AppendLine("  " + pair.Key + " = " + pair.Value);
                sb.AppendLine("Model part GUID: " + issue.ModelPartId);
                sb.AppendLine("Model transformation: " + (issue.RawModelPartTransformation ?? "<empty>"));
                sb.AppendLine("Camera XML: " + (issue.RawCameraPosition ?? "<empty>"));
                sb.AppendLine("Source BCF description: " + (issue.Description ?? ""));
                sb.AppendLine("Source BCF author: " + (issue.SourceBcfAuthor ?? ""));
                sb.AppendLine("Source BCF status: " + (issue.SourceBcfStatus ?? ""));
                sb.AppendLine(new string('-', 90));
            }
            return sb.ToString();
        }

        private static void AppendObject(StringBuilder sb, string label, IDataObject obj)
        {
            sb.AppendLine("[" + label + "]");
            sb.AppendLine("Id: " + obj.Id);
            sb.AppendLine("ParentId: " + obj.ParentId);
            sb.AppendLine("Type: " + (obj.Type == null ? "<null>" : obj.Type.Name + " | " + obj.Type.Title));
            sb.AppendLine("DisplayName: " + (obj.DisplayName ?? string.Empty));
            sb.AppendLine("Created: " + obj.Created.ToString("O"));
            sb.AppendLine("Creator: " + FormatPerson(obj.Creator));
            sb.AppendLine("ChildrenCount: " + (obj.Children == null ? 0 : obj.Children.Count));
            sb.AppendLine("RelationsCount: " + (obj.Relations == null ? 0 : obj.Relations.Count));
            sb.AppendLine("AccessRecordsCount: " + (obj.Access2 == null ? 0 : obj.Access2.Count));
            sb.AppendLine("Attributes:");

            if (obj.Attributes == null || obj.Attributes.Count == 0)
            {
                sb.AppendLine("  <none>");
            }
            else
            {
                foreach (var pair in obj.Attributes.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                    sb.AppendLine("  " + pair.Key + " = " + FormatValue(pair.Value));
            }

            if (obj.TypesByChildren != null && obj.TypesByChildren.Count > 0)
            {
                sb.AppendLine("TypesByChildren:");
                foreach (var pair in obj.TypesByChildren)
                    sb.AppendLine("  " + pair.Key + " -> TypeId " + pair.Value);
            }

            sb.AppendLine();
        }

        private static string FormatPerson(IPerson person)
        {
            if (person == null)
                return "<null>";
            return person.Id + " | " + person.DisplayName + " | " + person.ActualName + " | " + person.Login;
        }

        private static string FormatValue(object value)
        {
            if (value == null)
                return "<null>";

            var bytes = value as byte[];
            if (bytes != null)
                return "<byte[" + bytes.Length + "]>";

            var text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            text = text.Replace("\r", "\\r").Replace("\n", "\\n");
            if (text.Length > 12000)
                text = text.Substring(0, 12000) + "... <truncated, total chars=" + text.Length + ">";
            return text;
        }
    }
}
