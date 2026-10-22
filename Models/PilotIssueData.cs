using System;
using System.Collections.Generic;

namespace PilotBcfExchange.Models
{
    public sealed class PilotIssueData
    {
        public PilotIssueData()
        {
            Comments = new List<PilotCommentData>();
            PilotElementIds = new List<Guid>();
            DirectIfcGuids = new List<string>();
            OriginalSelectionIfcGuids = new List<string>();
            HiddenIfcGuids = new List<string>();
            SourceAuthoringToolIds = new Dictionary<string, string>(StringComparer.Ordinal);
            SourceBcfSnapshot = new Dictionary<string, string>(StringComparer.Ordinal);
            BcfCommentIdsByPilotMessageId = new Dictionary<Guid, Guid>();
            InitialBcfCommentGuids = new HashSet<Guid>();
        }

        public Guid Id { get; set; }
        public string TypeName { get; set; }
        public string TypeTitle { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public DateTime CreationDate { get; set; }
        public string CreationAuthor { get; set; }
        public string AssignedTo { get; set; }
        public string Status { get; set; }
        public IList<PilotCommentData> Comments { get; }
        public IList<Guid> PilotElementIds { get; }
        public IList<string> DirectIfcGuids { get; }
        public IList<string> OriginalSelectionIfcGuids { get; }
        public IList<string> HiddenIfcGuids { get; }
        public IDictionary<string, string> SourceAuthoringToolIds { get; }
        public bool HasSourceBcfVisibility { get; set; }
        public bool SourceDefaultVisibility { get; set; } = true;
        public string RawCameraPosition { get; set; }
        public string RawSnapshot { get; set; }
        public string RawVisibility { get; set; }
        public Guid ModelPartId { get; set; }
        public string RawModelPartTransformation { get; set; }
        public Guid SourceBcfTopicGuid { get; set; }
        public string SourceBcfTitle { get; set; }
        public string SourceBcfDescription { get; set; }
        public string LocalDescription { get; set; }
        public IDictionary<string, string> SourceBcfSnapshot { get; }
        public IDictionary<Guid, Guid> BcfCommentIdsByPilotMessageId { get; }
        public ISet<Guid> InitialBcfCommentGuids { get; }
        public string RawBcfMetadata { get; set; }
        public string MetadataStorageLocation { get; set; }
        public string SourceBcfAuthor { get; set; }
        public string SourceBcfStatus { get; set; }
    }
}
