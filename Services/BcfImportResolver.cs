using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ascon.Pilot.Bim.SDK.ModelStorage;
using Ascon.Pilot.SDK;
using PilotBcfExchange.Infrastructure;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    internal sealed class BcfImportResolver
    {
        private readonly IObjectsRepository _repository;
        private readonly IModelStorage _modelStorage;
        private readonly DateTime _modelVersion;
        private readonly ObjectLoader _loader;
        private readonly IType _remarksFolderType;

        public BcfImportResolver(IObjectsRepository repository, IModelStorage modelStorage, DateTime modelVersion)
        {
            _repository = repository;
            _modelStorage = modelStorage;
            _modelVersion = modelVersion;
            _loader = new ObjectLoader(repository);
            _remarksFolderType = repository.GetType("bim_modelRemarksFolder");
        }

        public async Task ResolveAsync(IEnumerable<BcfImportTopic> topics)
        {
            foreach (var topic in topics)
                await ResolveTopicAsync(topic).ConfigureAwait(false);
        }

        private async Task ResolveTopicAsync(BcfImportTopic topic)
        {
            topic.PilotTypeName = "bim_modelIssue";
            var issueType = _repository.GetType("bim_modelIssue");
            topic.PilotTypeTitle = issueType == null ? "Замечание к модели" : issueType.Title;

            if (topic.IfcGuids.Count == 0)
            {
                topic.MatchMessage = "BCF не содержит IFC GUID";
                await ResolveFallbackFolderAsync(topic).ConfigureAwait(false);
                return;
            }

            foreach (var ifcGuid in topic.IfcGuids)
            {
                var elementGuid = IfcGuidConverter.ToGuid(ifcGuid);
                if (elementGuid == Guid.Empty)
                    continue;

                foreach (var modelPartId in _modelStorage.GetModelPartsIds())
                {
                    try
                    {
                        var elementId = new ModelElementId(elementGuid, modelPartId);
                        var element = _modelStorage.LoadElement(elementId, _modelVersion);
                        if (element == null)
                            continue;

                        topic.PilotElementId = elementGuid;
                        topic.PilotElementVersion = element.Version;
                        topic.ModelPartId = modelPartId;
                        topic.RemarksFolderId = await LoadModelPartDataAsync(topic, modelPartId).ConfigureAwait(false);
                        topic.ObjectMatched = topic.RemarksFolderId != Guid.Empty;
                        topic.MatchMessage = topic.ObjectMatched
                            ? "Объект найден в модели"
                            : "Объект найден, но папка замечаний не найдена";
                        return;
                    }
                    catch
                    {
                        // Искомый BIM-элемент может принадлежать другой части модели.
                    }
                }
            }

            topic.MatchMessage = "IFC-объект не найден в открытой модели";
            await ResolveFallbackFolderAsync(topic).ConfigureAwait(false);
        }

        private async Task ResolveFallbackFolderAsync(BcfImportTopic topic)
        {
            foreach (var modelPartId in _modelStorage.GetModelPartsIds())
            {
                var folderId = await LoadModelPartDataAsync(topic, modelPartId).ConfigureAwait(false);
                if (folderId == Guid.Empty)
                    continue;

                topic.ModelPartId = modelPartId;
                topic.RemarksFolderId = folderId;
                return;
            }
        }

        private static string ShortPreview(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "<пусто>";

            // В предупреждении достаточно небольшой выдержки без переводов строк.
            var compact = value.Trim().Replace('\r', ' ').Replace('\n', ' ');
            return compact.Length > 140 ? compact.Substring(0, 140) + "…" : compact;
        }

        private async Task<Guid> LoadModelPartDataAsync(BcfImportTopic topic, Guid modelPartId)
        {
            if (_remarksFolderType == null || modelPartId == Guid.Empty)
                return Guid.Empty;

            try
            {
                var modelPart = await _loader.LoadAsync(modelPartId).ConfigureAwait(false);

                // Отсутствующее преобразование допустимо для нового проекта без смещения.
                // Но отсутствие и непонятную сериализацию нужно различать: подставлять
                // единичную матрицу для произвольного содержимого атрибута опасно.
                topic.PilotModelPartTransformation = null;
                topic.PilotModelPartTransformationDiagnostic = null;

                object rawTransformation;
                if (modelPart.Attributes == null ||
                    !modelPart.Attributes.TryGetValue("bim_transformation", out rawTransformation))
                {
                    topic.PilotModelPartTransformationDiagnostic =
                        "атрибут bim_transformation отсутствует в части модели " + modelPartId.ToString("D");
                }
                else if (rawTransformation == null)
                {
                    topic.PilotModelPartTransformationDiagnostic =
                        "значение bim_transformation равно null в части модели " + modelPartId.ToString("D");
                }
                else
                {
                    topic.PilotModelPartTransformation = Convert.ToString(rawTransformation);
                    var rawText = topic.PilotModelPartTransformation ?? string.Empty;
                    topic.PilotModelPartTransformationDiagnostic =
                        "часть модели " + modelPartId.ToString("D") +
                        ", тип bim_transformation: " + rawTransformation.GetType().Name +
                        ", длина: " + rawText.Length +
                        ", начало: «" + ShortPreview(rawText) + "»";
                }

                return modelPart.TypesByChildren
                    .Where(x => x.Value == _remarksFolderType.Id)
                    .Select(x => x.Key)
                    .FirstOrDefault();
            }
            catch (Exception ex)
            {
                topic.PilotModelPartTransformationDiagnostic =
                    "не удалось загрузить часть модели " + modelPartId.ToString("D") +
                    ": " + ex.Message;
                return Guid.Empty;
            }
        }
    }
}
