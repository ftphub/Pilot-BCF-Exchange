using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Ascon.Pilot.SDK;
using Ascon.Pilot.SDK.Data;
using PilotBcfExchange.Infrastructure;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    internal sealed class PilotIssueReader
    {
        private static readonly Regex GuidRegex = new Regex(
            @"(?<![0-9A-Fa-f])(?:\{)?[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}(?:\})?(?![0-9A-Fa-f])",
            RegexOptions.Compiled);

        private static readonly Regex IfcGuidRegex = new Regex(
            @"(?<![0-9A-Za-z_$])[0-3][0-9A-Za-z_$]{21}(?![0-9A-Za-z_$])",
            RegexOptions.Compiled);

        private static readonly Regex BcfTopicGuidRegex = new Regex(
            @"BCF\s*Topic\s*GUID\s*:\s*(?<guid>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly IObjectsRepository _repository;
        private readonly IMessagesRepository _messagesRepository;
        private readonly ObjectLoader _objectLoader;
        private readonly IDictionary<Guid, string> _stateTitles;

        public PilotIssueReader(IObjectsRepository repository, IMessagesRepository messagesRepository)
        {
            _repository = repository;
            _messagesRepository = messagesRepository;
            _objectLoader = new ObjectLoader(repository);
            _stateTitles = LoadStateTitles(repository);
        }

        public Task<PilotIssueReadResult> LoadAsync(Guid modelId)
        {
            return LoadCoreAsync(modelId, null);
        }

        // Fresh scan: no cross-request cache, so changes by other users are seen.
        // Only matched issues require expensive chat and viewpoint reads.
        public Task<PilotIssueReadResult> LoadForTopicsAsync(Guid modelId, ISet<Guid> topicGuids)
        {
            if (topicGuids == null || topicGuids.Count == 0)
                return LoadCoreAsync(modelId, null);
            return LoadCoreAsync(modelId, topicGuids);
        }

        private async Task<PilotIssueReadResult> LoadCoreAsync(Guid modelId, ISet<Guid> topicGuids)
        {
            var model = await _objectLoader.LoadAsync(modelId).ConfigureAwait(false);
            var result = new PilotIssueReadResult
            {
                ProjectName = string.IsNullOrWhiteSpace(model.DisplayName) ? "Pilot BIM model" : model.DisplayName
            };

            var remarksFolderType = _repository.GetType("bim_modelRemarksFolder");
            var viewPointType = _repository.GetType("bim_viewPoint");

            if (remarksFolderType == null)
            {
                result.Warnings.Add("В конфигурации Pilot не найден тип bim_modelRemarksFolder.");
                return result;
            }

            // В Pilot-BIM папка bim_modelRemarksFolder не является прямым потомком
            // консолидированной модели. По штатной конфигурации она находится внутри
            // частей модели (bim_modelPart / другие типы частей), а правая панель Pilot
            // агрегирует замечания со всех частей. Поэтому ищем папки рекурсивно по
            // графу разрешённых типов, а не только среди прямых детей ModelId.
            var folders = await FindRemarksFoldersAsync(model, remarksFolderType).ConfigureAwait(false);
            if (folders.Count == 0)
            {
                var modelTypeName = model.Type == null ? "неизвестен" : model.Type.Name;
                result.Warnings.Add(
                    "В дереве открытой модели не найдены папки bim_modelRemarksFolder. " +
                    "ModelId=" + model.Id + ", тип=" + modelTypeName + ".");
                return result;
            }

            var typeMap = _repository.GetTypes().ToDictionary(x => x.Id);
            var loadedIssueIds = new HashSet<Guid>();

            foreach (var folder in folders)
            {
                var ownerModelPartId = folder.ParentId;
                string rawModelPartTransformation = null;
                if (ownerModelPartId != Guid.Empty)
                {
                    try
                    {
                        var modelPart = await _objectLoader.LoadAsync(ownerModelPartId).ConfigureAwait(false);
                        rawModelPartTransformation = Convert.ToString(GetAttribute(modelPart, "bim_transformation"));
                    }
                    catch
                    {
                        // Само замечание всё равно можно прочитать. Если преобразование части
                        // модели недоступно, экспортёр не будет использовать сценовую камеру
                        // для связанного IFC-объекта и перейдёт к резервному механизму.
                    }
                }

                foreach (var child in folder.TypesByChildren.OrderBy(x => x.Key))
                {
                    if (viewPointType != null && child.Value == viewPointType.Id)
                        continue;

                    if (!loadedIssueIds.Add(child.Key))
                        continue;

                    IType issueType;
                    if (!typeMap.TryGetValue(child.Value, out issueType))
                        continue;

                    var issueObject = await _objectLoader.LoadAsync(child.Key).ConfigureAwait(false);
                    if (issueObject.ObjectStateInfo.State != ObjectState.Alive)
                        continue;
                    if (topicGuids != null && !topicGuids.Contains(issueObject.Id))
                    {
                        // Skip only if the authoritative private metadata proves
                        // that this issue is unrelated. Legacy records without a
                        // usable Topic GUID still need full comment inspection.
                        var stored = Convert.ToString(GetAttribute(issueObject, BcfRoundtripMetadata.AttributeName));
                        if (!string.IsNullOrWhiteSpace(stored) &&
                            stored.Contains("BCF Viewpoint Metadata v1"))
                        {
                            var match = BcfTopicGuidRegex.Match(stored);
                            Guid storedTopicGuid;
                            if (match.Success && Guid.TryParse(match.Groups["guid"].Value, out storedTopicGuid) &&
                                !topicGuids.Contains(storedTopicGuid))
                                continue;
                        }
                        else if (issueObject.Type != null && issueObject.Type.Name == "bim_modelIssue" &&
                                 string.IsNullOrWhiteSpace(stored))
                        {
                            // A native Pilot remark can match by its object ID only;
                            // legacy imports without the private attribute may have
                            // a Topic GUID in comments, so inspect those below.
                        }
                    }

                    try
                    {
                        var issue = await CreateIssueAsync(
                            issueObject,
                            issueType,
                            viewPointType,
                            ownerModelPartId,
                            rawModelPartTransformation,
                            topicGuids == null).ConfigureAwait(false);
                        result.Issues.Add(issue);
                    }
                    catch (Exception ex)
                    {
                        result.Warnings.Add("Не удалось прочитать замечание " + child.Key + ": " + ex.Message);
                    }
                }
            }

            if (result.Issues.Count == 0)
                result.Warnings.Add("Найдено папок замечаний: " + folders.Count + ", но активных замечаний в них не обнаружено.");

            return result;
        }

        private async Task<List<IDataObject>> FindRemarksFoldersAsync(IDataObject root, IType remarksFolderType)
        {
            var allTypes = _repository.GetTypes().ToList();

            // Строим обратное замыкание по метаданным: оставляем только те типы,
            // из которых по цепочке разрешённых дочерних типов можно дойти до
            // bim_modelRemarksFolder. Это позволяет корректно пройти через
            // bim_coordinationModel -> bim_modelPartFolder -> bim_modelPart -> remarks.
            var pathTypeIds = new HashSet<int> { remarksFolderType.Id };
            bool changed;
            do
            {
                changed = false;
                foreach (var type in allTypes)
                {
                    if (pathTypeIds.Contains(type.Id) || type.Children == null)
                        continue;

                    if (type.Children.Any(pathTypeIds.Contains))
                    {
                        pathTypeIds.Add(type.Id);
                        changed = true;
                    }
                }
            }
            while (changed);

            var folders = new List<IDataObject>();
            var visited = new HashSet<Guid>();
            var queue = new Queue<IDataObject>();
            queue.Enqueue(root);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (!visited.Add(current.Id))
                    continue;

                foreach (var child in current.TypesByChildren)
                {
                    if (child.Value == remarksFolderType.Id)
                    {
                        var folder = await _objectLoader.LoadAsync(child.Key).ConfigureAwait(false);
                        if (folder.ObjectStateInfo.State == ObjectState.Alive)
                            folders.Add(folder);
                        continue;
                    }

                    if (!pathTypeIds.Contains(child.Value))
                        continue;

                    var branch = await _objectLoader.LoadAsync(child.Key).ConfigureAwait(false);
                    if (branch.ObjectStateInfo.State == ObjectState.Alive)
                        queue.Enqueue(branch);
                }
            }

            return folders;
        }

        private async Task<PilotIssueData> CreateIssueAsync(
            IDataObject source,
            IType issueType,
            IType viewPointType,
            Guid modelPartId,
            string rawModelPartTransformation,
            bool loadViewPoint)
        {
            var title = FirstAttribute(source, "description", "text", "name", "annotation");
            if (string.IsNullOrWhiteSpace(title))
                title = string.IsNullOrWhiteSpace(source.DisplayName) ? "Замечание " + source.Id : source.DisplayName;

            var description = FirstAttribute(source, "annotation");

            var issue = new PilotIssueData
            {
                Id = source.Id,
                TypeName = issueType.Name,
                TypeTitle = string.IsNullOrWhiteSpace(issueType.Title) ? issueType.Name : issueType.Title,
                Title = title.Trim(),
                Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
                LocalDescription = Convert.ToString(GetAttribute(source, "annotation")) ?? string.Empty,
                CreationDate = source.Created,
                CreationAuthor = GetObjectTitle(source.Creator),
                AssignedTo = ResolveOrganisationAttribute(GetAttribute(source, "remark_responsible", "executor")),
                Status = ResolveState(GetAttribute(source, "state")),
                ModelPartId = modelPartId,
                RawModelPartTransformation = rawModelPartTransformation
            };

            ParseObjectReferences(Convert.ToString(GetAttribute(source, "bimObjectId")), issue);
            await LoadCommentsAsync(issue).ConfigureAwait(false);
            // Сначала читаем скрытый атрибут серверной конфигурации. Для старых
            // замечаний и конфигураций без него поддерживаем прежние сообщения.
            var rawMetadata = Convert.ToString(GetAttribute(source, BcfRoundtripMetadata.AttributeName));
            if (BcfRoundtripMetadata.TryRead(rawMetadata, issue))
            {
                issue.MetadataStorageLocation = "атрибут bim_modelIssue." + BcfRoundtripMetadata.AttributeName;
                // If this configuration has a real annotation field, it remains
                // authoritative. Otherwise the current description is the private
                // BCF Pilot Description, not the last incoming BCF baseline.
                if (source.Type != null && source.Type.Attributes != null &&
                    source.Type.Attributes.Any(x => x.Name == "annotation"))
                    issue.LocalDescription = Convert.ToString(GetAttribute(source, "annotation")) ?? string.Empty;
                issue.Description = issue.LocalDescription;
            }
            else
            {
                issue.SourceBcfTopicGuid = FindSourceBcfTopicGuid(issue.Comments);
                BcfRoundtripMetadata.Read(issue.Comments, issue);
                if (issue.SourceBcfTopicGuid != Guid.Empty && issue.SourceBcfDescription != null)
                    issue.LocalDescription = issue.SourceBcfDescription;
            }
            if (issue.SourceBcfTopicGuid != Guid.Empty &&
                string.Equals(issue.Description, issue.Title, StringComparison.Ordinal))
                issue.Description = null;
            foreach (var comment in issue.Comments.ToList())
            {
                if (BcfRoundtripMetadata.IsInternalMessage(comment.Text))
                {
                    if (comment.Text.StartsWith("Описание из BCF:", StringComparison.OrdinalIgnoreCase))
                        issue.Description = comment.Text.Substring("Описание из BCF:".Length).Trim();
                    issue.Comments.Remove(comment);
                    continue;
                }

                // Возвращаем подлинный идентификатор исходного BCF-комментария,
                // не раскрывая внутренние служебные поля в экспортируемом BCF.
                if (comment.Text != null && comment.Text.StartsWith("Комментарий из BCF", StringComparison.Ordinal))
                {
                    var separator = comment.Text.IndexOf(":\r\n", StringComparison.Ordinal);
                    if (separator < 0)
                        separator = comment.Text.IndexOf(":\n", StringComparison.Ordinal);
                    if (separator >= 0)
                        comment.Text = comment.Text.Substring(separator + (comment.Text[separator + 1] == '\r' ? 3 : 2));
                    var marker = System.Text.RegularExpressions.Regex.Match(
                        comment.Text ?? string.Empty,
                        @"\r?\nBCF Comment GUID:\s*([0-9a-fA-F-]{36})\s*$");
                    Guid commentGuid;
                    if (marker.Success && Guid.TryParse(marker.Groups[1].Value, out commentGuid))
                    {
                        comment.Id = commentGuid;
                        comment.Text = comment.Text.Substring(0, marker.Index).TrimEnd();
                    }
                }
            }
            // Resolve comments added with 1.2.9.3 through the private server-side
            // mapping. Legacy 1.2.9.2 GUIDs in the visible text remain supported.
            foreach (var comment in issue.Comments)
            {
                Guid originalBcfId;
                if (issue.BcfCommentIdsByPilotMessageId.TryGetValue(comment.PilotMessageId, out originalBcfId))
                    comment.Id = originalBcfId;
            }
            if (loadViewPoint)
                await LoadViewPointAsync(source, viewPointType, issue).ConfigureAwait(false);

            return issue;
        }

        private async Task LoadCommentsAsync(PilotIssueData issue)
        {
            try
            {
                var chat = await _messagesRepository.LoadChatAsync(issue.Id).ConfigureAwait(false);
                if (chat == null || chat.Id != issue.Id)
                    return;

                var messages = await _messagesRepository
                    .LoadMessagesAsync(chat.Id, DateTime.MinValue, DateTime.MaxValue, int.MaxValue)
                    .ConfigureAwait(false);

                foreach (var message in messages
                    .Where(x => x.Type == MessageType.TextMessage || x.Type == MessageType.MessageAnswer)
                    .OrderBy(x => x.ClientDateUtc))
                {
                    var textMessage = message;
                    if (message.RelatedMessages != null)
                    {
                        var edited = message.RelatedMessages
                            .Where(x => x.Type == MessageType.EditTextMessage)
                            .OrderByDescending(x => x.ClientDateUtc)
                            .FirstOrDefault();
                        if (edited != null)
                            textMessage = edited;
                    }

                    var data = textMessage.GetData<ITextMessageData>();
                    var author = _repository.GetPerson(message.CreatorId);
                    issue.Comments.Add(new PilotCommentData
                    {
                        Id = textMessage.Id,
                        PilotMessageId = message.Id,
                        Date = message.ClientDateUtc.ToLocalTime(),
                        Author = author == null ? message.CreatorId.ToString() : GetObjectTitle(author),
                        Text = data == null ? string.Empty : data.Text
                    });
                }
            }
            catch
            {
                // У части замечаний чат может отсутствовать. Это не блокирует экспорт.
            }
        }

        private static Guid FindSourceBcfTopicGuid(IEnumerable<PilotCommentData> comments)
        {
            foreach (var comment in comments ?? Enumerable.Empty<PilotCommentData>())
            {
                if (string.IsNullOrWhiteSpace(comment.Text))
                    continue;

                var match = BcfTopicGuidRegex.Match(comment.Text);
                Guid topicGuid;
                if (match.Success && Guid.TryParse(match.Groups["guid"].Value, out topicGuid))
                    return topicGuid;
            }

            return Guid.Empty;
        }

        private async Task LoadViewPointAsync(IDataObject issueObject, IType viewPointType, PilotIssueData issue)
        {
            if (viewPointType == null)
                return;

            var viewPointId = issueObject.TypesByChildren
                .Where(x => x.Value == viewPointType.Id)
                .Select(x => x.Key)
                .FirstOrDefault();

            if (viewPointId == Guid.Empty)
                return;

            var viewPoint = await _objectLoader.LoadAsync(viewPointId).ConfigureAwait(false);
            if (viewPoint.ObjectStateInfo.State != ObjectState.Alive)
                return;

            issue.RawCameraPosition = Convert.ToString(GetAttribute(viewPoint, "cameraPosition"));
            issue.RawSnapshot = Convert.ToString(GetAttribute(viewPoint, "image"));
            issue.RawVisibility = Convert.ToString(GetAttribute(viewPoint, "nodesVisibility"));
        }

        private static string FirstAttribute(IDataObject source, params string[] names)
        {
            foreach (var name in names)
            {
                object value;
                if (source.Attributes.TryGetValue(name, out value))
                {
                    var text = Convert.ToString(value);
                    if (!string.IsNullOrWhiteSpace(text))
                        return text;
                }
            }

            return null;
        }

        private static object GetAttribute(IDataObject source, params string[] names)
        {
            foreach (var name in names)
            {
                object value;
                if (source.Attributes.TryGetValue(name, out value) && value != null)
                    return value;
            }

            return null;
        }

        private string ResolveState(object value)
        {
            if (value == null)
                return string.Empty;

            var state = value as IUserState;
            if (state != null)
                return state.Title;

            Guid stateId;
            if (value is Guid)
                stateId = (Guid)value;
            else if (!Guid.TryParse(Convert.ToString(value), out stateId))
                return Convert.ToString(value);

            string title;
            return _stateTitles.TryGetValue(stateId, out title) ? title : stateId.ToString();
        }

        private string ResolveOrganisationAttribute(object value)
        {
            if (value == null)
                return string.Empty;

            var names = new List<string>();
            AppendOrganisationNames(value, names);
            return string.Join(", ", names.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());
        }

        private void AppendOrganisationNames(object value, IList<string> result)
        {
            if (value == null)
                return;

            if (value is int)
            {
                result.Add(GetObjectTitle(_repository.GetOrganisationUnit((int)value)));
                return;
            }

            if (value is long)
            {
                var number = (long)value;
                if (number >= int.MinValue && number <= int.MaxValue)
                    result.Add(GetObjectTitle(_repository.GetOrganisationUnit((int)number)));
                return;
            }

            if (!(value is string) && value is IEnumerable)
            {
                foreach (var item in (IEnumerable)value)
                    AppendOrganisationNames(item, result);
                return;
            }

            var text = Convert.ToString(value);
            int id;
            if (int.TryParse(text, out id))
            {
                result.Add(GetObjectTitle(_repository.GetOrganisationUnit(id)));
                return;
            }

            result.Add(GetObjectTitle(value));
        }

        private static string GetObjectTitle(object value)
        {
            if (value == null)
                return string.Empty;

            foreach (var propertyName in new[] { "DisplayName", "Title", "Name", "Login" })
            {
                var property = value.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
                if (property == null)
                    continue;

                var propertyValue = Convert.ToString(property.GetValue(value, null));
                if (!string.IsNullOrWhiteSpace(propertyValue))
                    return propertyValue;
            }

            return Convert.ToString(value);
        }

        private static IDictionary<Guid, string> LoadStateTitles(IObjectsRepository repository)
        {
            var result = new Dictionary<Guid, string>();
            try
            {
                foreach (var state in repository.GetUserStates())
                {
                    if (state != null && !result.ContainsKey(state.Id))
                        result[state.Id] = state.Title;
                }
            }
            catch
            {
                // На старых конфигурациях статусы будут выведены как GUID.
            }

            return result;
        }

        private static void ParseObjectReferences(string raw, PilotIssueData issue)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return;

            foreach (Match match in IfcGuidRegex.Matches(raw))
            {
                if (!issue.DirectIfcGuids.Contains(match.Value))
                    issue.DirectIfcGuids.Add(match.Value);
            }

            foreach (Match match in GuidRegex.Matches(raw))
            {
                Guid id;
                if (Guid.TryParse(match.Value.Trim('{', '}'), out id) && !issue.PilotElementIds.Contains(id))
                    issue.PilotElementIds.Add(id);
            }
        }
    }

    internal sealed class PilotIssueReadResult
    {
        public PilotIssueReadResult()
        {
            Issues = new List<PilotIssueData>();
            Warnings = new List<string>();
        }

        public string ProjectName { get; set; }
        public IList<PilotIssueData> Issues { get; }
        public IList<string> Warnings { get; }
    }
}
