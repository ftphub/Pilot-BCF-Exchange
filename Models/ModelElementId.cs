using System;
using Ascon.Pilot.Bim.SDK;

namespace PilotBcfExchange.Models
{
    internal sealed class ModelElementId : IModelElementId
    {
        public ModelElementId(Guid elementId, Guid modelPartId)
        {
            ElementId = elementId;
            ModelPartId = modelPartId;
        }

        public Guid ElementId { get; }
        public Guid ModelPartId { get; }
    }
}
