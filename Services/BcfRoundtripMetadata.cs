using System;
using System.Collections.Generic;
using System.Linq;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    /// <summary>
    /// Сохраняет данные исходного BCF в текстовом атрибуте замечания Pilot,
    /// если он предусмотрен конфигурацией. Для остальных конфигураций
    /// используется совместимый со старой версией служебный комментарий.
    /// </summary>
    internal static class BcfRoundtripMetadata
    {
        // Добавляется администратором конфигурации Pilot к типу bim_modelIssue.
        // Атрибут должен быть строковым и скрытым от обычных пользователей.
        public const string AttributeName = "bcf_exchange_metadata";
        private const string Header = "BCF Viewpoint Metadata v1";
        private const string TopicGuidPrefix = "BCF Topic GUID: ";
        private const string SourceDescriptionPrefix = "BCF Source Description: ";
        private const string PilotDescriptionPrefix = "BCF Pilot Description: ";
        private const string SourceAuthorPrefix = "BCF Source Author: ";
        private const string SourceStatusPrefix = "BCF Source Status: ";
        private const string Selection = "BCF Selected IFC GUIDs: ";
        private const string Hidden = "BCF Hidden IFC GUIDs: ";
        private const string ToolIds = "BCF AuthoringToolIds: ";
        private const string DefaultVisibility = "BCF Default Visibility: ";
        public const string AppliedCommentMapPrefix = "BCF Sync Applied Comment Map: ";

        public static string Create(BcfImportTopic topic)
        {
            return TopicGuidPrefix + topic.TopicGuid.ToString("D") + "\r\n" +
                   Header + "\r\n" +
                   Selection + string.Join(";", topic.IfcGuids.Where(IfcGuidConverter.IsIfcGuid)) + "\r\n" +
                   Hidden + string.Join(";", topic.HiddenIfcGuids.Where(IfcGuidConverter.IsIfcGuid)) + "\r\n" +
                   ToolIds + string.Join(";", topic.AuthoringToolIds
                       .Where(x => IfcGuidConverter.IsIfcGuid(x.Key))
                       .Select(x => x.Key + "=" + x.Value.Replace(";", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty))) + "\r\n" +
                   DefaultVisibility + (topic.DefaultVisibility ? "true" : "false") + "\r\n" +
                   SourceDescriptionPrefix + Base64(topic.Description) + "\r\n" +
                   PilotDescriptionPrefix + Base64(topic.Description) + "\r\n" +
                   SourceAuthorPrefix + Base64(topic.CreationAuthor) + "\r\n" +
                   SourceStatusPrefix + Base64(topic.TopicStatus) + "\r\n" + BcfChangeSnapshot.Serialize(topic);
        }

        public static void Read(IEnumerable<PilotCommentData> comments, PilotIssueData issue)
        {
            foreach (var comment in comments)
            {
                if (TryRead(comment.Text, issue))
                {
                    issue.MetadataStorageLocation = "служебное сообщение Pilot (совместимость)";
                    return;
                }
            }
        }

        /// <summary>
        /// Считывает серверный текстовый атрибут либо старый служебный комментарий.
        /// Формат содержит исходный Topic GUID, BCF Selection и Visibility.Exceptions.
        /// </summary>
        public static bool TryRead(string text, PilotIssueData issue)
        {
            if (string.IsNullOrWhiteSpace(text) || !text.Contains(Header))
                return false;

            issue.RawBcfMetadata = text;
            var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            string currentPilotDescription = null;
            foreach (var line in lines)
            {
                if (line.StartsWith(TopicGuidPrefix, StringComparison.Ordinal))
                {
                    Guid guid;
                    if (Guid.TryParse(line.Substring(TopicGuidPrefix.Length).Trim(), out guid))
                        issue.SourceBcfTopicGuid = guid;
                }
                else if (line.StartsWith(Selection, StringComparison.Ordinal))
                    AddIfcs(issue.OriginalSelectionIfcGuids, line.Substring(Selection.Length));
                else if (line.StartsWith(Hidden, StringComparison.Ordinal))
                    AddIfcs(issue.HiddenIfcGuids, line.Substring(Hidden.Length));
                else if (line.StartsWith(ToolIds, StringComparison.Ordinal))
                {
                    foreach (var pair in line.Substring(ToolIds.Length).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var separator = pair.IndexOf('=');
                        if (separator <= 0)
                            continue;
                        var guid = pair.Substring(0, separator).Trim();
                        var authoringId = pair.Substring(separator + 1).Trim();
                        if (IfcGuidConverter.IsIfcGuid(guid) && authoringId.Length > 0)
                            issue.SourceAuthoringToolIds[guid] = authoringId;
                    }
                }
                else if (line.StartsWith(DefaultVisibility, StringComparison.Ordinal))
                {
                    bool defaultVisibility;
                    if (bool.TryParse(line.Substring(DefaultVisibility.Length).Trim(), out defaultVisibility))
                    {
                        issue.SourceDefaultVisibility = defaultVisibility;
                        issue.HasSourceBcfVisibility = true;
                    }
                }
                else if (line.StartsWith(BcfChangeSnapshot.CommentIdsPrefix, StringComparison.Ordinal))
                {
                    foreach (var token in line.Substring(BcfChangeSnapshot.CommentIdsPrefix.Length)
                        .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        Guid id;
                        if (Guid.TryParse(token, out id) && id != Guid.Empty)
                            issue.InitialBcfCommentGuids.Add(id);
                    }
                }
                else if (line.StartsWith(AppliedCommentMapPrefix, StringComparison.Ordinal))
                {
                    foreach (var pair in line.Substring(AppliedCommentMapPrefix.Length)
                        .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var separator = pair.IndexOf('=');
                        Guid messageId, bcfId;
                        if (separator > 0 && Guid.TryParse(pair.Substring(0, separator), out messageId) &&
                            Guid.TryParse(pair.Substring(separator + 1), out bcfId) &&
                            messageId != Guid.Empty && bcfId != Guid.Empty)
                            issue.BcfCommentIdsByPilotMessageId[messageId] = bcfId;
                    }
                }
                else if (line.StartsWith(BcfChangeSnapshot.FingerprintsPrefix, StringComparison.Ordinal))
                {
                    BcfChangeSnapshot.TryParseFingerprints(
                        line.Substring(BcfChangeSnapshot.FingerprintsPrefix.Length), issue.SourceBcfSnapshot);
                }
                else if (line.StartsWith(BcfChangeSnapshot.TitlePrefix, StringComparison.Ordinal))
                {
                    issue.SourceBcfTitle = BcfChangeSnapshot.DecodeTitle(
                        line.Substring(BcfChangeSnapshot.TitlePrefix.Length));
                }
                else if (line.StartsWith(SourceDescriptionPrefix, StringComparison.Ordinal))
                {
                    var decoded = FromBase64(line.Substring(SourceDescriptionPrefix.Length));
                    if (decoded != null)
                    {
                        issue.Description = decoded;
                        issue.SourceBcfDescription = decoded;
                    }
                }
                else if (line.StartsWith(PilotDescriptionPrefix, StringComparison.Ordinal))
                {
                    currentPilotDescription = FromBase64(line.Substring(PilotDescriptionPrefix.Length));
                }
                else if (line.StartsWith(SourceAuthorPrefix, StringComparison.Ordinal))
                {
                    var decoded = FromBase64(line.Substring(SourceAuthorPrefix.Length));
                    if (decoded != null)
                        issue.SourceBcfAuthor = decoded;
                }
                else if (line.StartsWith(SourceStatusPrefix, StringComparison.Ordinal))
                {
                    var decoded = FromBase64(line.Substring(SourceStatusPrefix.Length));
                    if (decoded != null)
                        issue.SourceBcfStatus = decoded;
                }
            }
            // Old FIX3 records did not have a separate local-description value.
            // In that case their original BCF description is the only known safe
            // starting value. Never confuse the native 'description' (title) with it.
            issue.LocalDescription = currentPilotDescription ?? issue.SourceBcfDescription ?? string.Empty;
            return true;
        }

        // Acknowledge or accept an incoming BCF description independently of
        // the original baseline and without changing the Pilot remark title.
        public static string WithPilotDescription(string original, string description)
        {
            if (string.IsNullOrWhiteSpace(original) || !original.Contains(Header))
                throw new InvalidOperationException("Нет серверных BCF-метаданных для описания.");
            var lines = original.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
            lines.RemoveAll(x => x.StartsWith(PilotDescriptionPrefix, StringComparison.Ordinal));
            lines.Add(PilotDescriptionPrefix + Base64(description));
            return string.Join("\r\n", lines).TrimEnd('\r', '\n');
        }

        // Keep original metadata bytes/lines, including topic, IFC selection, camera and all
        // unrelated fingerprints. Only the applied-comment ledger and the Comments hash move.
        public static string WithAppliedComments(string original,
            IDictionary<Guid, Guid> map, string appliedCommentsHash)
        {
            if (string.IsNullOrWhiteSpace(original) || !original.Contains(Header))
                throw new InvalidOperationException("Нет серверных BCF-метаданных для обновления.");
            var lines = original.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Where(x => !x.StartsWith(AppliedCommentMapPrefix, StringComparison.Ordinal)).ToList();
            if (!string.IsNullOrEmpty(appliedCommentsHash))
            {
                var index = lines.FindIndex(x => x.StartsWith(BcfChangeSnapshot.FingerprintsPrefix, StringComparison.Ordinal));
                if (index < 0) throw new InvalidOperationException("Не найден контрольный снимок BCF.");
                var values = new Dictionary<string, string>(StringComparer.Ordinal);
                if (!BcfChangeSnapshot.TryParseFingerprints(
                    lines[index].Substring(BcfChangeSnapshot.FingerprintsPrefix.Length), values))
                    throw new InvalidOperationException("Контрольный снимок BCF повреждён.");
                values["Comments"] = appliedCommentsHash;
                lines[index] = BcfChangeSnapshot.FingerprintsPrefix +
                    string.Join(";", values.OrderBy(x => x.Key, StringComparer.Ordinal)
                        .Select(x => x.Key + "=" + x.Value));
            }
            if (map.Count > 0)
                lines.Add(AppliedCommentMapPrefix + string.Join(";", map.OrderBy(x => x.Key)
                    .Select(x => x.Key.ToString("D") + "=" + x.Value.ToString("D"))));
            return string.Join("\r\n", lines).TrimEnd('\r', '\n');
        }

        // 1.2.9.4: advance ONLY the successfully applied Title/Description baselines.
        // Comments, camera, visibility and all other metadata must remain unchanged.
        public static string WithAppliedText(string original, BcfImportTopic topic,
            bool applyTitle, bool applyDescription)
        {
            if (!applyTitle && !applyDescription)
                throw new InvalidOperationException("Нет выбранных текстовых полей для обновления.");
            if (string.IsNullOrWhiteSpace(original) || !original.Contains(Header))
                throw new InvalidOperationException("Не найдены исходные серверные метаданные BCF.");
            var lines = original.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
            var snapshotIndex = lines.FindIndex(x => x.StartsWith(BcfChangeSnapshot.FingerprintsPrefix, StringComparison.Ordinal));
            var titleIndex = lines.FindIndex(x => x.StartsWith(BcfChangeSnapshot.TitlePrefix, StringComparison.Ordinal));
            var descIndex = lines.FindIndex(x => x.StartsWith(SourceDescriptionPrefix, StringComparison.Ordinal));
            if (snapshotIndex < 0 || (applyTitle && titleIndex < 0) || (applyDescription && descIndex < 0))
                throw new InvalidOperationException("Исходный контрольный снимок BCF неполон.");
            var saved = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!BcfChangeSnapshot.TryParseFingerprints(
                    lines[snapshotIndex].Substring(BcfChangeSnapshot.FingerprintsPrefix.Length), saved))
                throw new InvalidOperationException("Контрольный снимок BCF повреждён.");
            var incoming = BcfChangeSnapshot.Create(topic);
            if (applyTitle)
            {
                saved["Title"] = incoming["Title"];
                lines[titleIndex] = BcfChangeSnapshot.TitlePrefix + BcfChangeSnapshot.EncodeTitle(topic.Title);
            }
            if (applyDescription)
            {
                saved["Description"] = incoming["Description"];
                lines[descIndex] = SourceDescriptionPrefix + Base64(topic.Description);
            }
            lines[snapshotIndex] = BcfChangeSnapshot.FingerprintsPrefix +
                string.Join(";", saved.OrderBy(x => x.Key, StringComparer.Ordinal)
                    .Select(x => x.Key + "=" + x.Value));
            return string.Join("\r\n", lines).TrimEnd('\r', '\n');
        }

        private static string Base64(string text)
        {
            return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text ?? string.Empty));
        }

        private static string FromBase64(string raw)
        {
            try
            {
                return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(raw.Trim()));
            }
            catch (FormatException)
            {
                return null;
            }
        }

        private static void AddIfcs(IList<string> destination, string serialized)
        {
            foreach (var item in serialized.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var guid = item.Trim();
                if (IfcGuidConverter.IsIfcGuid(guid) && !destination.Contains(guid))
                    destination.Add(guid);
            }
        }

        public static bool IsInternalMessage(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;
            return text.StartsWith("BCF Topic GUID:", StringComparison.OrdinalIgnoreCase) ||
                   text.StartsWith("Описание из BCF:", StringComparison.OrdinalIgnoreCase) ||
                   text.StartsWith("Статус в BCF:", StringComparison.OrdinalIgnoreCase) ||
                   text.StartsWith("Автор BCF:", StringComparison.OrdinalIgnoreCase);
        }
    }
}
