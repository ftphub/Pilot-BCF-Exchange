using System;
using System.Collections.Generic;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    /// <summary>Explicit user decision for an independently changed BCF text field.</summary>
    internal enum TextResolutionChoice { Skip, KeepPilot, AcceptBcf }

    internal sealed class BcfTextResolutionRequest
    {
        public BcfImportTopic Topic { get; set; }
        public TextResolutionChoice TitleChoice { get; set; }
        public TextResolutionChoice DescriptionChoice { get; set; }
        // The values actually displayed in the choice dialog. Check them again
        // after retrieving the issue, before any write, to prevent stale choices.
        public string ExpectedPilotTitle { get; set; }
        public string ExpectedPilotDescription { get; set; }
        public string ExpectedSourceTitle { get; set; }
        public string ExpectedSourceDescription { get; set; }
    }

    /// <summary>
    /// Pure fail-closed validation for a three-way text reconciliation.
    /// Skip never changes a local field OR its BCF baseline. KeepPilot acknowledges
    /// the new remote value in the baseline without overwriting the Pilot field.
    /// AcceptBcf both acknowledges the remote baseline and writes the local field.
    /// </summary>
    internal static class BcfTextConflictResolution
    {
        public static void Validate(BcfTextResolutionRequest request, PilotIssueData existing)
        {
            if (request == null || request.Topic == null || existing == null)
                throw new InvalidOperationException("Нет данных для сверки замечания.");
            var topic = request.Topic;
            if (topic.TopicGuid == Guid.Empty || topic.ExistingPilotIssueId != existing.Id ||
                (existing.SourceBcfTopicGuid != topic.TopicGuid && existing.Id != topic.TopicGuid))
                throw new InvalidOperationException("Несовпадение BCF Topic GUID и замечания Pilot.");
            if (request.TitleChoice == TextResolutionChoice.Skip &&
                request.DescriptionChoice == TextResolutionChoice.Skip)
                throw new InvalidOperationException("Пользователь не выбрал ни одного текстового поля.");
            if (string.IsNullOrWhiteSpace(existing.RawBcfMetadata) ||
                existing.MetadataStorageLocation == null ||
                !existing.MetadataStorageLocation.StartsWith("атрибут ", StringComparison.Ordinal))
                throw new InvalidOperationException("Нет серверной истории BCF для безопасной записи.");
            if (existing.SourceBcfSnapshot == null || existing.SourceBcfSnapshot.Count == 0)
                throw new InvalidOperationException("Отсутствует контрольный снимок BCF.");
            if (!Same(existing.Title, request.ExpectedPilotTitle) ||
                !Same(existing.LocalDescription, request.ExpectedPilotDescription) ||
                !Same(existing.SourceBcfTitle, request.ExpectedSourceTitle) ||
                !Same(existing.SourceBcfDescription, request.ExpectedSourceDescription))
                throw new InvalidOperationException("Данные Pilot изменились после открытия окна сравнения. Повторите импорт.");

            ValidateField("Title", request.TitleChoice, existing.SourceBcfTitle, topic.Title, existing.SourceBcfSnapshot);
            ValidateField("Description", request.DescriptionChoice, existing.SourceBcfDescription, topic.Description, existing.SourceBcfSnapshot);
        }

        private static void ValidateField(string field, TextResolutionChoice choice, string baseline,
            string incoming, IDictionary<string, string> fingerprints)
        {
            if (choice == TextResolutionChoice.Skip) return;
            if (choice != TextResolutionChoice.KeepPilot && choice != TextResolutionChoice.AcceptBcf)
                throw new InvalidOperationException("Неподдерживаемый выбор для поля " + field);
            string stored;
            if (baseline == null || !fingerprints.TryGetValue(field, out stored) ||
                !string.Equals(stored, BcfChangeSnapshot.TextFingerprint(baseline), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Повреждена или отсутствует исходная версия поля " + field);
            if (string.Equals(stored, BcfChangeSnapshot.TextFingerprint(incoming), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Поле " + field + " не изменено во входящем BCF.");
        }

        internal static bool Same(string left, string right)
        {
            return string.Equals(BcfChangeSnapshot.Clean(left), BcfChangeSnapshot.Clean(right), StringComparison.Ordinal);
        }
    }
}
