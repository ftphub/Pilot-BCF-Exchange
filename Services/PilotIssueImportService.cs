using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Ascon.Pilot.Bim.SDK.ModelStorage;
using Ascon.Pilot.Bim.SDK.ModelViewer;
using Ascon.Pilot.SDK;
using Ascon.Pilot.SDK.Data;
using PilotBcfExchange.Infrastructure;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    internal sealed class PilotIssueImportService
    {
        private readonly IObjectsRepository _repository;
        private readonly IObjectModifier _modifier;
        private readonly IMessagesRepository _messagesRepository;
        private readonly IMessageBuilder _messageBuilder;
        private readonly ObjectLoader _loader;
        private readonly IModelViewer _modelViewer;
        private readonly IModelStorage _modelStorage;
        private readonly DateTime _modelVersion;

        public PilotIssueImportService(
            IObjectsRepository repository,
            IObjectModifier modifier,
            IMessagesRepository messagesRepository,
            IMessageBuilder messageBuilder,
            IModelViewer modelViewer,
            IModelStorage modelStorage,
            DateTime modelVersion)
        {
            _repository = repository;
            _modifier = modifier;
            _messagesRepository = messagesRepository;
            _messageBuilder = messageBuilder;
            _modelViewer = modelViewer;
            _modelStorage = modelStorage;
            _modelVersion = modelVersion;
            _loader = new ObjectLoader(repository);
        }

        public async Task<PilotImportResult> ImportAsync(IEnumerable<BcfImportTopic> topics)
        {
            var result = new PilotImportResult();
            var topicList = topics == null ? new List<BcfImportTopic>() : topics.ToList();

            // Проверяем дубли непосредственно перед созданием объектов. Даже если пользователь
            // вручную отметил дубликат в окне импорта, второй объект с тем же BCF Topic GUID
            // создан не будет.
            if (_modelViewer != null)
            {
                var duplicateDetector = new BcfTopicDuplicateDetector(_repository, _messagesRepository);
                await duplicateDetector.MarkDuplicatesAsync(_modelViewer.ModelId, topicList).ConfigureAwait(false);
            }

            var topicsToCreate = topicList.Where(x => !x.DuplicateDetected).ToList();
            var issueType = _repository.GetType("bim_modelIssue");
            var hasPrivateMetadata = HasAttribute(issueType, BcfRoundtripMetadata.AttributeName);
            if (topicsToCreate.Count > 0 && !hasPrivateMetadata)
                result.Warnings.Add("Скрытый атрибут bim_modelIssue." + BcfRoundtripMetadata.AttributeName +
                    " не найден в конфигурации Pilot. Исходные метаданные будут сохранены в служебном " +
                    "сообщении обсуждения, чтобы не потерять обратный обмен BCF и защиту от дублей.");
            result.DuplicateTopics = topicList.Count - topicsToCreate.Count;

            // Пространственные данные Pilot подготавливаем до создания объектов базы.
            // Если placement получить невозможно, импорт будет отклонён ДО записи:
            // создание BIM-замечаний без корректной привязки вызывало ошибку в Pilot 26.19.
            if (_modelViewer != null && _modelStorage != null)
            {
                var sceneService = new PilotImportSceneDataService(_modelViewer, _modelStorage, _modelVersion);
                var sceneWarnings = await sceneService.PrepareAsync(topicsToCreate);
                foreach (var warning in sceneWarnings)
                    result.Warnings.Add(warning);
            }

            foreach (var topic in topicsToCreate)
            {
                try
                {
                    // Final server-side safety gate: do NOT create Pilot BIM remarks
                    // if the BCF lacks an IFC object, the element cannot be matched,
                    // or native Pilot placement could not be prepared. A 26.19
                    // RemarksViewModel NullReferenceException was reproduced for
                    // deliberately unlinked BCF 3.0 test topics.
                    if (_modelViewer == null || _modelStorage == null ||
                        !topic.ObjectMatched || topic.PilotElementId == Guid.Empty ||
                        topic.ModelPartId == Guid.Empty ||
                        topic.PilotElementVersion == default(DateTime) ||
                        string.IsNullOrWhiteSpace(topic.PilotPlacementXml))
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title +
                            "»: создание запрещено: IFC-элемент не сопоставлен или отсутствует " +
                            "native placement Pilot. Ничего не записано в базу.");
                        continue;
                    }

                    if (topic.RemarksFolderId == Guid.Empty)
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title + "»: не найдена папка замечаний Pilot.");
                        continue;
                    }

                    var folder = await _loader.LoadAsync(topic.RemarksFolderId).ConfigureAwait(false);
                    var type = ResolveType(topic, result.Warnings);
                    if (type == null)
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title + "»: в конфигурации отсутствует bim_modelIssue.");
                        continue;
                    }

                    // Creating an issue without a valid child viewpoint or required
                    // spatial attributes can also leave a corrupt renderable record.
                    if (_repository.GetType("bim_viewPoint") == null ||
                        !HasAttribute(type, "bimObjectId") ||
                        !HasAttribute(type, "bimObjectVersion") ||
                        !HasAttribute(type, "placement"))
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title +
                            "»: в конфигурации отсутствует тип bim_viewPoint или " +
                            "обязательные BIM-атрибуты. Создание отменено.");
                        continue;
                    }

                    var currentPerson = _repository.GetCurrentPerson();
                    var currentPosition = currentPerson == null || currentPerson.MainPosition == null
                        ? 0
                        : currentPerson.MainPosition.Position;

                    var builder = _modifier.Create(folder, type);

                    // Атрибуты OrgUnit Pilot хранит как int[] даже при AllowMultiSelect=False.
                    // Диагностика штатного замечания подтвердила System.Int32[]. Скалярный int
                    // делал импортированное замечание недоступным для редактирования.
                    SetOrgUnitIfPresent(builder, type, "initiator", currentPosition);
                    SetIssueText(builder, type, topic.Title, topic.Description);
                    var metadataInAttribute = false;
                    if (hasPrivateMetadata)
                    {
                        try
                        {
                            builder.SetAttribute(BcfRoundtripMetadata.AttributeName,
                                BcfRoundtripMetadata.Create(topic));
                            metadataInAttribute = true;
                        }
                        catch (Exception ex)
                        {
                            result.Warnings.Add("«" + topic.Title +
                                "»: не удалось записать скрытый атрибут BCF. " +
                                "Будет использовано служебное сообщение: " + ex.Message);
                        }
                    }

                    var linkPrepared = false;
                    if (topic.ObjectMatched && topic.PilotElementId != Guid.Empty &&
                        topic.PilotElementVersion != default(DateTime) &&
                        !string.IsNullOrWhiteSpace(topic.PilotPlacementXml))
                    {
                        SetIfPresent(builder, type, "bimObjectId", topic.PilotElementId.ToString("D"));

                        // Диагностика штатного замечания показала короткую строку DateTime
                        // в инвариантной культуре, а не ISO-формат с часовым поясом.
                        SetIfPresent(builder, type, "bimObjectVersion",
                            topic.PilotElementVersion.ToLocalTime().ToString(CultureInfo.InvariantCulture));
                        SetIfPresent(builder, type, "placement", topic.PilotPlacementXml);
                        linkPrepared = true;
                    }


                    var responsible = ResolvePersonPosition(topic.AssignedTo);
                    if (responsible != 0)
                        SetOrgUnitIfPresent(builder, type, "remark_responsible", responsible);

                    var stateId = ResolveStateId(topic.TopicStatus);
                    if (stateId != Guid.Empty)
                        SetIfPresent(builder, type, "state", stateId);

                    // У штатного замечания модели есть дочерний bim_viewPoint. Создаём его
                    // в той же транзакции, чтобы Pilot не увидел частично созданное замечание
                    // с BIM-привязкой.
                    if (linkPrepared)
                    {
                        var viewPointType = _repository.GetType("bim_viewPoint");
                        if (viewPointType != null)
                        {
                            var viewPointBuilder = _modifier.Create(builder.DataObject, viewPointType);
                            SetIfPresent(viewPointBuilder, viewPointType, "name",
                                string.IsNullOrWhiteSpace(topic.Title) ? "BCF viewpoint" : topic.Title.Trim());
                            SetIfPresent(viewPointBuilder, viewPointType, "cameraPosition", topic.PilotCameraPositionXml);
                            SetIfPresent(viewPointBuilder, viewPointType, "image", topic.PilotImageXml);
                            SetIfPresent(viewPointBuilder, viewPointType, "clipPlanes",
                                PilotImportSceneDataService.EmptyClipPlanesXml());
                        }
                        else
                        {
                            result.Warnings.Add("«" + topic.Title + "»: тип bim_viewPoint отсутствует в конфигурации Pilot.");
                        }
                    }

                    var newIssueId = builder.DataObject.Id;
                    _modifier.Apply();
                    result.ImportedTopics++;
                    if (linkPrepared)
                        result.LinkedTopics++;

                    var messages = BuildMessages(topic, metadataInAttribute);
                    if (messages.Count > 0)
                    {
                        await EnsureChatAsync(newIssueId, topic.Title).ConfigureAwait(false);
                        foreach (var message in messages)
                        {
                            var outgoing = _messageBuilder
                                .CreateMessage(MessageType.TextMessage, newIssueId)
                                .AddText(message, false)
                                .Message;
                            await _messagesRepository.SendMessageAsync(outgoing).ConfigureAwait(false);
                            result.ImportedComments++;
                        }
                    }
                }
                catch (Exception ex)
                {
                    result.FailedTopics++;
                    result.Warnings.Add("«" + topic.Title + "»: " + ex.Message);
                }
            }

            return result;
        }

        /// <summary>
        /// TEST: append ONLY genuinely new comments identified by BCF Comment GUID.
        /// No changes to objects, views, camera, status, or snapshot baseline.
        /// Performs a fresh read before sending to avoid duplicate comments on retries.
        /// </summary>
        public async Task<PilotCommentUpdateResult> AppendNewCommentsAsync(IEnumerable<BcfImportTopic> topics)
        {
            var result = new PilotCommentUpdateResult();
            var requested = topics == null ? new List<BcfImportTopic>() : topics.ToList();
            if (requested.Count == 0 || _modelViewer == null)
                return result;

            var read = await new PilotIssueReader(_repository, _messagesRepository)
                .LoadForTopicsAsync(_modelViewer.ModelId,
                    new HashSet<Guid>(requested.Where(x => x.TopicGuid != Guid.Empty).Select(x => x.TopicGuid)))
                .ConfigureAwait(false);
            var byId = read.Issues.ToDictionary(x => x.Id);
            var processedTopics = new HashSet<Guid>();
            foreach (var topic in requested)
            {
                try
                {
                    if (!processedTopics.Add(topic.TopicGuid)) continue;
                    PilotIssueData existing;
                    if (!topic.DuplicateDetected || !topic.CanUpdateComments ||
                        topic.ExistingPilotIssueId == Guid.Empty ||
                        !byId.TryGetValue(topic.ExistingPilotIssueId, out existing) ||
                        (existing.Id != topic.TopicGuid && existing.SourceBcfTopicGuid != topic.TopicGuid) ||
                        existing.SourceBcfSnapshot.Count == 0)
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title + "»: нет подтверждённой связи с BCF или истории.");
                        continue;
                    }
                    if (topic.Comments.Count > 0 && existing.Comments.Count == 0)
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title + "»: чат пуст или недоступен; запись остановлена.");
                        continue;
                    }
                    // Never send clean messages before we know that the SDK is able to
                    // persist their original GUIDs in the SAME Pilot database.
                    var source = await _loader.LoadAsync(existing.Id).ConfigureAwait(false);
                    var type = _repository.GetType("bim_modelIssue");
                    if (!HasAttribute(type, BcfRoundtripMetadata.AttributeName) ||
                        string.IsNullOrWhiteSpace(existing.RawBcfMetadata) ||
                        !MetadataWriter.CanEdit(_modifier, source))
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title + "»: безопасная скрытая запись GUID недоступна. " +
                            "Нужен строковый bcf_exchange_metadata с правами редактирования и поддерживаемый SDK.");
                        continue;
                    }
                    if (BcfCommentSyncGuard.HasConflictingHistory(topic, existing))
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title + "»: исходный комментарий был изменён или удалён в BCF. " +
                            "Добавление и подтверждение заблокированы до ручной сверки.");
                        continue;
                    }
                    var known = new HashSet<Guid>(existing.Comments.Where(c => c.Id != Guid.Empty).Select(c => c.Id));
                    var cleanBodies = new HashSet<string>(existing.Comments.Select(c => BcfChangeSnapshot.Clean(c.Text)),
                        StringComparer.Ordinal);
                    var pending = new List<BcfImportComment>();
                    bool uncertain = false;
                    foreach (var comment in topic.Comments)
                    {
                        var body = BcfChangeSnapshot.Clean(comment.Text);
                        if (comment.Id == Guid.Empty)
                        {
                            if (!cleanBodies.Contains(body)) uncertain = true;
                        }
                        else if (!known.Contains(comment.Id) && !pending.Any(x => x.Id == comment.Id))
                        {
                            // If metadata saving was interrupted after sending a chat
                            // message, the same body may exist without its GUID map.
                            // Never create a duplicate: require manual reconciliation.
                            if (cleanBodies.Contains(body)) uncertain = true;
                            else pending.Add(comment);
                        }
                    }
                    if (uncertain)
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title + "»: найден комментарий без однозначной " +
                            "идентификации (или после незавершённой записи). Требуется ручная сверка.");
                        continue;
                    }
                    if (pending.Count > 0)
                        await EnsureChatAsync(existing.Id, existing.Title).ConfigureAwait(false);
                    var map = new Dictionary<Guid, Guid>(existing.BcfCommentIdsByPilotMessageId);
                    var metadata = existing.RawBcfMetadata;
                    foreach (var comment in pending)
                    {
                        // Chat and object attribute are two different SDK operations:
                        // if the second fails, stop immediately and protect retries.
                        var outgoing = _messageBuilder
                            .CreateMessage(MessageType.TextMessage, existing.Id)
                            .AddText(FormatBcfComment(comment), false).Message;
                        await _messagesRepository.SendMessageAsync(outgoing).ConfigureAwait(false);
                        result.AddedComments++;
                        map[outgoing.Id] = comment.Id;
                        metadata = BcfRoundtripMetadata.WithAppliedComments(metadata, map, null);
                        MetadataWriter.Save(_modifier, source, metadata);
                        cleanBodies.Add(BcfChangeSnapshot.Clean(comment.Text));
                    }
                    // Update ONLY Comments fingerprint, not status/title/camera/etc.
                    // Every BCF comment is either old or now mapped in Pilot.
                    var allKnown = new HashSet<Guid>(known);
                    foreach (var x in pending) allKnown.Add(x.Id);
                    var allResolved = topic.Comments.All(c => c.Id != Guid.Empty
                        ? allKnown.Contains(c.Id) : cleanBodies.Contains(BcfChangeSnapshot.Clean(c.Text)));
                    if (allResolved)
                    {
                        string newHash = BcfChangeSnapshot.Create(topic)["Comments"];
                        metadata = BcfRoundtripMetadata.WithAppliedComments(metadata, map, newHash);
                        MetadataWriter.Save(_modifier, source, metadata);
                        result.BaselinesUpdated++;
                    }
                    else
                        result.Warnings.Add("«" + topic.Title + "»: контрольный снимок комментариев не обновлён: не все сообщения подтверждены.");
                    if (allResolved) result.UpdatedTopics++;
                }
                catch (Exception ex)
                {
                    result.FailedTopics++;
                    result.Warnings.Add("«" + topic.Title + "»: " + ex.Message +
                        ". При повторной попытке сначала проверьте обсуждение и метаданные.");
                }
            }
            return result;
        }

        /// <summary>
        /// 1.2.9.4 TEST: conflict-free title/description only. Never creates a new
        /// topic or changes status, comments, camera, selection or viewpoints.
        /// Both text attributes and the matching baseline are committed together.
        /// </summary>
        public async Task<PilotTextUpdateResult> UpdateTextAsync(IEnumerable<BcfImportTopic> topics)
        {
            var result = new PilotTextUpdateResult();
            if (_modelViewer == null || topics == null) return result;
            var requested = topics.ToList();
            if (requested.Count == 0) return result;
            var read = await new PilotIssueReader(_repository, _messagesRepository)
                .LoadForTopicsAsync(_modelViewer.ModelId,
                    new HashSet<Guid>(requested.Where(x => x.TopicGuid != Guid.Empty).Select(x => x.TopicGuid)))
                .ConfigureAwait(false);
            var issues = read.Issues.ToDictionary(x => x.Id);
            var seen = new HashSet<Guid>();
            foreach (var topic in requested)
            {
                try
                {
                    if (!seen.Add(topic.TopicGuid)) continue;
                    PilotIssueData existing;
                    if (!topic.DuplicateDetected || topic.ExistingPilotIssueId == Guid.Empty ||
                        !issues.TryGetValue(topic.ExistingPilotIssueId, out existing) ||
                        (existing.Id != topic.TopicGuid && existing.SourceBcfTopicGuid != topic.TopicGuid))
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title + "»: существующий Topic не подтверждён.");
                        continue;
                    }
                    BcfTopicChangeDetector.Analyze(topic, existing);
                    if (!topic.CanUpdateText || existing.SourceBcfSnapshot.Count == 0 ||
                        string.IsNullOrWhiteSpace(existing.RawBcfMetadata) ||
                        existing.MetadataStorageLocation == null ||
                        !existing.MetadataStorageLocation.StartsWith("атрибут ", StringComparison.Ordinal))
                    {
                        result.SkippedTopics++;
                        result.Warnings.Add("«" + topic.Title + "»: конфликт, неполная история или нет доступного серверного атрибута.");
                        continue;
                    }
                    var source = await _loader.LoadAsync(existing.Id).ConfigureAwait(false);
                    object currentMetadata;
                    if (!source.Attributes.TryGetValue(BcfRoundtripMetadata.AttributeName, out currentMetadata) ||
                        !string.Equals(Convert.ToString(currentMetadata), existing.RawBcfMetadata,
                            StringComparison.Ordinal))
                        throw new InvalidOperationException("Метаданные замечания изменились после чтения. " +
                            "Перезапустите импорт и повторите сравнение.");
                    if (!MetadataWriter.CanEdit(_modifier, source))
                        throw new NotSupportedException("SDK не позволяет редактировать существующее замечание.");
                    var updateTitle = topic.PendingTitleChange;
                    var updateDescription = topic.PendingDescriptionChange;
                    // Even if current Pilot already equals incoming BCF, advance the
                    // baseline, but skip rewriting an identical field.
                    var writeTitle = updateTitle && !string.Equals(
                        BcfChangeSnapshot.Clean(existing.Title), BcfChangeSnapshot.Clean(topic.Title), StringComparison.Ordinal);
                    var writeDescription = updateDescription && !string.Equals(
                        BcfChangeSnapshot.Clean(existing.LocalDescription), BcfChangeSnapshot.Clean(topic.Description), StringComparison.Ordinal);
                    var metadata = BcfRoundtripMetadata.WithAppliedText(existing.RawBcfMetadata, topic,
                        updateTitle, updateDescription);
                    MetadataWriter.SaveTextUpdate(_modifier, source, metadata,
                        existing.Title, topic.Title, writeTitle, topic.Description, writeDescription);
                    result.UpdatedTopics++;
                    if (updateTitle) result.TitleBaselinesUpdated++;
                    if (updateDescription) result.DescriptionBaselinesUpdated++;
                }
                catch (Exception ex)
                {
                    result.FailedTopics++;
                    result.Warnings.Add("«" + topic.Title + "»: " + ex.Message);
                }
            }
            return result;
        }

        /// <summary>
        /// 1.2.9.6 TEST: user-selected three-way reconciliation of Title and
        /// Description only. Re-read server state, verify original base hashes,
        /// compare what user saw to current Pilot, then write selected attributes
        /// and their matching baselines in ONE IObjectModifier.Apply call.
        /// </summary>
        public async Task<PilotTextResolutionResult> ResolveTextAsync(BcfTextResolutionRequest request)
        {
            var result = new PilotTextResolutionResult();
            if (_modelViewer == null || request == null || request.Topic == null)
                throw new InvalidOperationException("Нет выбранного замечания для разрешения конфликта.");
            var read = await new PilotIssueReader(_repository, _messagesRepository)
                .LoadForTopicsAsync(_modelViewer.ModelId,
                    new HashSet<Guid> { request.Topic.TopicGuid }).ConfigureAwait(false);
            var existing = read.Issues.FirstOrDefault(x => x.Id == request.Topic.ExistingPilotIssueId);
            BcfTextConflictResolution.Validate(request, existing);
            var source = await _loader.LoadAsync(existing.Id).ConfigureAwait(false);
            object currentMetadata;
            if (source == null || !source.Attributes.TryGetValue(BcfRoundtripMetadata.AttributeName, out currentMetadata) ||
                !string.Equals(Convert.ToString(currentMetadata), existing.RawBcfMetadata, StringComparison.Ordinal))
                throw new InvalidOperationException("Метаданные Pilot изменились. Повторно откройте BCF и сравнение.");
            if (!MetadataWriter.CanEdit(_modifier, source))
                throw new NotSupportedException("Pilot SDK не позволяет редактировать это замечание.");

            // Independently check the loaded object's visible attributes. This is
            // especially important when PilotIssueReader and ObjectLoader use caches.
            var supported = source.Type == null || source.Type.Attributes == null
                ? new List<string>() : source.Type.Attributes.Select(x => x.Name).ToList();
            var titleField = new[] { "description", "text", "name" }.FirstOrDefault(supported.Contains);
            if (request.TitleChoice != TextResolutionChoice.Skip)
            {
                if (titleField == null) throw new InvalidOperationException("Нет атрибута названия Pilot.");
                object actualTitle;
                if (!source.Attributes.TryGetValue(titleField, out actualTitle) ||
                    !BcfTextConflictResolution.Same(Convert.ToString(actualTitle), existing.Title))
                    throw new InvalidOperationException("Название изменилось после сравнения. Повторите импорт.");
            }
            if (request.DescriptionChoice != TextResolutionChoice.Skip && supported.Contains("annotation"))
            {
                object actualDescription;
                if (!source.Attributes.TryGetValue("annotation", out actualDescription) ||
                    !BcfTextConflictResolution.Same(Convert.ToString(actualDescription), existing.LocalDescription))
                    throw new InvalidOperationException("Описание изменилось после сравнения. Повторите импорт.");
            }
            // Without annotation the current Pilot description is held inside
            // bcf_exchange_metadata; the exact metadata comparison above protects it.
            var applyTitle = request.TitleChoice != TextResolutionChoice.Skip;
            var applyDescription = request.DescriptionChoice != TextResolutionChoice.Skip;
            var writeTitle = request.TitleChoice == TextResolutionChoice.AcceptBcf &&
                !BcfTextConflictResolution.Same(existing.Title, request.Topic.Title);
            var writeDescription = request.DescriptionChoice == TextResolutionChoice.AcceptBcf &&
                !BcfTextConflictResolution.Same(existing.LocalDescription, request.Topic.Description);
            var metadata = BcfRoundtripMetadata.WithAppliedText(existing.RawBcfMetadata,
                request.Topic, applyTitle, applyDescription);
            MetadataWriter.SaveTextUpdate(_modifier, source, metadata, existing.Title,
                request.Topic.Title, writeTitle, request.Topic.Description, writeDescription);
            result.UpdatedTopics = 1;
            result.TitleAccepted = request.TitleChoice == TextResolutionChoice.AcceptBcf ? 1 : 0;
            result.TitleKept = request.TitleChoice == TextResolutionChoice.KeepPilot ? 1 : 0;
            result.DescriptionAccepted = request.DescriptionChoice == TextResolutionChoice.AcceptBcf ? 1 : 0;
            result.DescriptionKept = request.DescriptionChoice == TextResolutionChoice.KeepPilot ? 1 : 0;
            return result;
        }

        private static string FormatBcfComment(BcfImportComment comment)
        {
            // The same format as new-topic import. PilotIssueReader extracts the original GUID.
            var prefix = new StringBuilder("Комментарий из BCF");
            if (!string.IsNullOrWhiteSpace(comment.Author))
                prefix.Append(" — ").Append(comment.Author.Trim());
            if (comment.Date != default(DateTime))
                prefix.Append(", ").Append(comment.Date.ToString("g"));
            return prefix + ":\r\n" + (comment.Text ?? string.Empty).TrimEnd();
        }

        private IType ResolveType(BcfImportTopic topic, IList<string> warnings)
        {
            var type = _repository.GetType("bim_modelIssue");
            if (!string.IsNullOrWhiteSpace(topic.TopicType) && type != null &&
                !string.Equals(topic.TopicType, type.Title, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(topic.TopicType, type.Name, StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add("«" + topic.Title + "»: тип BCF «" + topic.TopicType + "» импортирован как «" + type.Title + "».");
            }
            return type;
        }

        private static void SetIssueText(IObjectBuilder builder, IType type, string title, string description)
        {
            var text = string.IsNullOrWhiteSpace(title) ? "BCF замечание" : title.Trim();
            SetIfPresent(builder, type, "description", text);
            SetIfPresent(builder, type, "text", text);
            SetIfPresent(builder, type, "name", text);
            if (!string.IsNullOrWhiteSpace(description))
                SetIfPresent(builder, type, "annotation", description.Trim());
        }

        private static void SetIfPresent(IObjectBuilder builder, IType type, string attributeName, string value)
        {
            if (string.IsNullOrWhiteSpace(value) || !HasAttribute(type, attributeName))
                return;
            builder.SetAttribute(attributeName, value);
        }

        private static void SetIfPresent(IObjectBuilder builder, IType type, string attributeName, Guid value)
        {
            if (value == Guid.Empty || !HasAttribute(type, attributeName))
                return;
            builder.SetAttribute(attributeName, value);
        }

        private static void SetOrgUnitIfPresent(IObjectBuilder builder, IType type, string attributeName, int position)
        {
            if (position == 0 || !HasAttribute(type, attributeName))
                return;
            builder.SetAttribute(attributeName, new[] { position });
        }

        private static bool HasAttribute(IType type, string name)
        {
            return type != null && type.Attributes != null &&
                   type.Attributes.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        private int ResolvePersonPosition(string assignedTo)
        {
            if (string.IsNullOrWhiteSpace(assignedTo))
                return 0;

            var target = assignedTo.Trim();
            foreach (var person in _repository.GetPeople())
            {
                if (person == null)
                    continue;

                if (EqualsAny(target, person.DisplayName, person.ActualName, person.Login))
                    return person.MainPosition == null ? 0 : person.MainPosition.Position;
            }
            return 0;
        }

        private static bool EqualsAny(string value, params string[] candidates)
        {
            foreach (var candidate in candidates)
            {
                if (!string.IsNullOrWhiteSpace(candidate) &&
                    string.Equals(value, candidate, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private Guid ResolveStateId(string status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return Guid.Empty;

            var states = _repository.GetUserStates()
                .Where(x => x != null && string.Equals(x.Title, status.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();
            return states.Count == 1 ? states[0].Id : Guid.Empty;
        }

        private static IList<string> BuildMessages(BcfImportTopic topic, bool hasPrivateMetadata)
        {
            var result = new List<string>();
            if (!hasPrivateMetadata && !string.IsNullOrWhiteSpace(topic.Description))
                result.Add("Описание из BCF:\r\n" + topic.Description.Trim());

            foreach (var comment in topic.Comments)
            {
                var prefix = new StringBuilder("Комментарий из BCF");
                if (!string.IsNullOrWhiteSpace(comment.Author))
                    prefix.Append(" — ").Append(comment.Author.Trim());
                if (comment.Date != default(DateTime))
                    prefix.Append(", ").Append(comment.Date.ToString("g"));
                var text = prefix + ":\r\n" + (comment.Text ?? string.Empty);
                if (comment.Id != Guid.Empty)
                    text += "\r\nBCF Comment GUID: " + comment.Id.ToString("D");
                result.Add(text);
            }

            if (!hasPrivateMetadata && !string.IsNullOrWhiteSpace(topic.TopicStatus))
                result.Add("Статус в BCF: " + topic.TopicStatus);
            if (!hasPrivateMetadata && !string.IsNullOrWhiteSpace(topic.CreationAuthor))
                result.Add("Автор BCF: " + topic.CreationAuthor);
            // Одним сообщением сохраняем идентичность Topic и исходные компоненты точки взгляда.
            // Это необходимо для корректного повторного экспорта из Pilot.
            if (!hasPrivateMetadata)
                result.Add(BcfRoundtripMetadata.Create(topic));
            return result;
        }

        private async Task EnsureChatAsync(Guid issueId, string title)
        {
            var chat = await _messagesRepository.LoadChatAsync(issueId).ConfigureAwait(false);
            if (chat != null && chat.LastMessageId != null)
                return;

            var creation = _messageBuilder.CreateMessage(MessageType.ChatCreation, issueId)
                .AddChatCreationData(string.IsNullOrWhiteSpace(title) ? "BCF замечание" : title, string.Empty, ChatKind.ObjectRelated);
            await _messagesRepository.SendMessageAsync(creation.Message).ConfigureAwait(false);

            var relation = _messageBuilder.CreateMessage(MessageType.ChatRelation, issueId)
                .AddChatRelation(ChatRelationType.Relation, issueId);
            await _messagesRepository.SendMessageAsync(relation.Message).ConfigureAwait(false);
        }
    }

    internal sealed class PilotImportResult
    {
        public PilotImportResult()
        {
            Warnings = new List<string>();
        }

        public int ImportedTopics { get; set; }
        public int LinkedTopics { get; set; }
        public int ImportedComments { get; set; }
        public int SkippedTopics { get; set; }
        public int FailedTopics { get; set; }
        public int DuplicateTopics { get; set; }
        public IList<string> Warnings { get; private set; }
    }
}

namespace PilotBcfExchange.Services
{
    internal sealed class PilotCommentUpdateResult
    {
        public PilotCommentUpdateResult() { Warnings = new List<string>(); }
        public int AddedComments { get; set; }
        public int UpdatedTopics { get; set; }
        public int BaselinesUpdated { get; set; }
        public int SkippedTopics { get; set; }
        public int FailedTopics { get; set; }
        public IList<string> Warnings { get; private set; }
    }
}

namespace PilotBcfExchange.Services
{
    internal sealed class PilotTextUpdateResult
    {
        public PilotTextUpdateResult() { Warnings = new List<string>(); }
        public int UpdatedTopics { get; set; }
        public int TitleBaselinesUpdated { get; set; }
        public int DescriptionBaselinesUpdated { get; set; }
        public int SkippedTopics { get; set; }
        public int FailedTopics { get; set; }
        public IList<string> Warnings { get; private set; }
    }
}

namespace PilotBcfExchange.Services
{
    internal sealed class PilotTextResolutionResult
    {
        public int UpdatedTopics { get; set; }
        public int TitleAccepted { get; set; }
        public int TitleKept { get; set; }
        public int DescriptionAccepted { get; set; }
        public int DescriptionKept { get; set; }
    }
}
