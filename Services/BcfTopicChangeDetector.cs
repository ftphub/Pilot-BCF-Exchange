using System;
using System.Collections.Generic;
using System.Linq;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    /// <summary>Неразрушающий анализ расхождений. Не изменяет объекты Pilot.</summary>
    internal static class BcfTopicChangeDetector
    {
        private static readonly IDictionary<string, string> Labels = new Dictionary<string, string> {
            {"Title", "Название"}, {"Description", "Описание"}, {"Status", "Статус"},
            {"AssignedTo", "Ответственный"}, {"Comments", "Комментарии"},
            {"Selection", "IFC Selection"}, {"Visibility", "Видимость"},
            {"Camera", "Камера"}, {"Snapshot", "Снимок"}
        };

        public static void Analyze(BcfImportTopic topic, PilotIssueData existing)
        {
            topic.CanUpdateComments = false;
            topic.CanUpdateText = false;
            topic.PendingTitleChange = false;
            topic.PendingDescriptionChange = false;
            topic.PendingBcfComments = 0;
            topic.ComparisonSourceTitle = existing == null ? null : existing.SourceBcfTitle;
            topic.ComparisonPilotTitle = existing == null ? null : existing.Title;
            topic.ComparisonSourceDescription = existing == null ? null : existing.SourceBcfDescription;
            topic.ComparisonPilotDescription = existing == null ? null : existing.LocalDescription;
            if (existing == null)
            {
                topic.ChangeState = BcfImportChangeState.New;
                topic.ChangeSummary = "Новое замечание";
                topic.ChangeDetails = "Такой Topic GUID ещё не найден в Pilot. Можно создать замечание.";
                return;
            }

            if (existing.SourceBcfSnapshot.Count == 0)
            {
                topic.ChangeState = BcfImportChangeState.Unknown;
                topic.ChangeSummary = "Нет истории BCF";
                var savedIds = new HashSet<Guid>(existing.Comments.Where(x => x.Id != Guid.Empty).Select(x => x.Id));
                var newIds = topic.Comments.Where(x => x.Id != Guid.Empty && !savedIds.Contains(x.Id)).Count();
                topic.ChangeDetails = "Существующее замечание создано без снимка исходной версии BCF 1.2.9. " +
                    "Достоверно определить изменения нельзя, автоматическое обновление запрещено." +
                    (newIds > 0 ? " Возможных новых Comment GUID: " + newIds + "." : "") +
                    "\nСначала потребуется подтвердить базу сравнения в отдельной версии обновления.";
                return;
            }

            var incoming = BcfChangeSnapshot.Create(topic);
            var changed = incoming.Keys.Where(x =>
            {
                string previous;
                return !existing.SourceBcfSnapshot.TryGetValue(x, out previous) ||
                       !string.Equals(incoming[x], previous, StringComparison.OrdinalIgnoreCase);
            }).ToList();
            if (changed.Count == 0)
            {
                topic.ChangeState = BcfImportChangeState.Unchanged;
                var localTitleEdited = existing.SourceBcfTitle != null &&
                    !string.Equals(BcfChangeSnapshot.Clean(existing.Title),
                                   BcfChangeSnapshot.Clean(existing.SourceBcfTitle), StringComparison.Ordinal);
                topic.ChangeSummary = localTitleEdited ? "BCF без изменений; название Pilot изменено" : "BCF без изменений";
                topic.ChangeDetails = "Содержимое входящего BCF совпадает с исходным BCF, сохранённым при импорте. " +
                    (localTitleEdited ? "Название уже редактировалось в Pilot и останется нетронутым. " : "") +
                    "Остальные локальные изменения пока не проверяются.";
                return;
            }

            // Исходное название и исходное описание хранятся отдельно от текущей
            // карточки Pilot; сравниваем каждое поле по трём версиям.
            var titleChanged = changed.Contains("Title");
            var locallyChangedTitle = existing.SourceBcfTitle != null &&
                !string.Equals(BcfChangeSnapshot.Clean(existing.Title),
                               BcfChangeSnapshot.Clean(existing.SourceBcfTitle), StringComparison.Ordinal);
            var conflict = titleChanged && locallyChangedTitle &&
                !string.Equals(BcfChangeSnapshot.Clean(existing.Title), BcfChangeSnapshot.Clean(topic.Title), StringComparison.Ordinal);

            // Проверяем реальные сообщения Pilot, а не только контрольный хэш BCF.
            // Не допускаем update для старых импортов без опорного снимка.
            if (changed.Contains("Comments"))
            {
                var present = new HashSet<Guid>(existing.Comments.Where(c => c.Id != Guid.Empty).Select(c => c.Id));
                var presentBodies = new HashSet<string>(existing.Comments
                    .Select(c => BcfChangeSnapshot.Clean(c.Text)), StringComparer.Ordinal);
                topic.PendingBcfComments = topic.Comments.Count(c =>
                    c.Id != Guid.Empty ? !present.Contains(c.Id) : !presentBodies.Contains(BcfChangeSnapshot.Clean(c.Text)));
                // Never auto-update GUID-less new comments: no unambiguous identity.
                var pendingWithGuid = topic.Comments.Count(c => c.Id != Guid.Empty && !present.Contains(c.Id));
                // Even when 1.2.9.2 already appended all new messages, the
                // Comments baseline may still be stale. Permit a metadata-only
                // confirmation if all BCF comments can be identified in Pilot.
                topic.CanUpdateComments = topic.PendingBcfComments == pendingWithGuid &&
                    !BcfCommentSyncGuard.HasConflictingHistory(topic, existing);
            }

            // 1.2.9.4: compare independently against the ORIGINAL BCF baseline
            // and the ACTUAL current Pilot fields, not description reconstructed
            // from BCF metadata. Missing baseline -> manual inspection only.
            var descriptionChanged = changed.Contains("Description");
            var canCheckDescription = !descriptionChanged || existing.SourceBcfDescription != null;
            var originalDescription = BcfChangeSnapshot.Clean(existing.SourceBcfDescription);
            var pilotDescription = BcfChangeSnapshot.Clean(existing.LocalDescription);
            var incomingDescription = BcfChangeSnapshot.Clean(topic.Description);
            var descriptionConflict = descriptionChanged && canCheckDescription &&
                pilotDescription != originalDescription && pilotDescription != incomingDescription;
            var titleBaseAvailable = !titleChanged || existing.SourceBcfTitle != null;
            topic.PendingTitleChange = titleChanged;
            topic.PendingDescriptionChange = descriptionChanged;
            topic.CanUpdateText = (titleChanged || descriptionChanged) &&
                titleBaseAvailable && canCheckDescription && !conflict && !descriptionConflict;
            conflict = conflict || descriptionConflict;

            topic.ChangeState = conflict ? BcfImportChangeState.Conflict : BcfImportChangeState.Changed;
            topic.ChangeSummary = (conflict ? "Конфликт текста; " : "Изменено: ") +
                                  string.Join(", ", changed.Select(x => Labels[x]));
            if (topic.CanUpdateComments)
                topic.ChangeSummary += topic.PendingBcfComments > 0
                    ? "; новых комментариев: " + topic.PendingBcfComments
                    : "; можно подтвердить уже переданные комментарии";
            var commentConflict = changed.Contains("Comments") &&
                BcfCommentSyncGuard.HasConflictingHistory(topic, existing);
            topic.ChangeDetails = "Обнаружены изменения в новом BCF по сравнению с сохранённым исходным снимком:\n• " +
                                  string.Join("\n• ", changed.Select(x => Labels[x])) +
                                  (commentConflict ? "\n\nИзменён или удалён ранее переданный BCF-комментарий. " +
                                      "Автоматическое подтверждение комментариев заблокировано." : "") +
                                  (conflict ? "\n\nНазвание и/или описание изменено независимо в Pilot и BCF. " +
                                              "Автоматическая перезапись заблокирована; нужна ручная сверка." : "") +
                                  (topic.CanUpdateText ? "\n\nНазвание/описание можно безопасно обновить отдельной командой " +
                                     "после подтверждения пользователя. Остальные поля сохраняются." : "") +
                                  "\n\nКомментарии с GUID синхронизируются отдельной командой; " +
                                  "их контрольный отпечаток обновляется независимо. " +
                                  "Статусы, виды и камера НЕ изменяются.";
        }
    }
}
