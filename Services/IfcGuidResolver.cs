using System;
using System.Collections.Generic;
using System.Linq;
using Ascon.Pilot.Bim.SDK.ModelStorage;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    internal sealed class IfcGuidResolver
    {
        private readonly IModelStorage _storage;
        private readonly DateTime _modelVersion;
        private readonly IDictionary<Guid, string> _cache = new Dictionary<Guid, string>();
        private readonly IList<Guid> _modelPartIds;

        public IfcGuidResolver(IModelStorage storage, DateTime modelVersion)
        {
            _storage = storage;
            _modelVersion = modelVersion;
            _modelPartIds = storage.GetModelPartsIds().ToList();
        }

        public string Resolve(Guid pilotElementId, IList<string> warnings)
        {
            string cached;
            if (_cache.TryGetValue(pilotElementId, out cached))
                return cached;

            foreach (var modelPartId in _modelPartIds)
            {
                try
                {
                    var elementId = new ModelElementId(pilotElementId, modelPartId);
                    var element = _storage.LoadElement(elementId, _modelVersion);
                    if (element == null)
                        continue;

                    var properties = _storage.LoadElementProperties(elementId, _modelVersion);
                    foreach (var property in properties.SelectMany(x => x.Properties))
                    {
                        if (!string.Equals(property.Name, "GlobalId", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(property.Name, "IfcGuid", StringComparison.OrdinalIgnoreCase))
                            continue;

                        var value = Convert.ToString(property.Value)?.Trim();
                        if (IfcGuidConverter.IsIfcGuid(value))
                        {
                            _cache[pilotElementId] = value;
                            return value;
                        }

                        Guid readableGuid;
                        if (Guid.TryParse(value, out readableGuid))
                        {
                            var converted = IfcGuidConverter.FromGuid(readableGuid);
                            _cache[pilotElementId] = converted;
                            return converted;
                        }
                    }
                }
                catch
                {
                    // Пробуем следующую часть модели.
                }
            }

            // Для замечаний Pilot-BIM внутренний GUID связанного BIM-объекта может быть
            // читаемой формой того же IFC GlobalId. Это подтверждено тестом Pilot -> BCFier
            // for Renga: преобразованный идентификатор корректно находит исходный элемент.
            var fallback = IfcGuidConverter.FromGuid(pilotElementId);
            _cache[pilotElementId] = fallback;
            return fallback;
        }
    }
}
