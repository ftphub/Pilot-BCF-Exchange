using System;
using System.Collections.Generic;

namespace PilotBcfExchange.Models
{
    public enum BcfImportChangeState { New, Changed, Unchanged, Conflict, Unknown }

    public sealed class BcfImportTopic
    {
        public BcfImportTopic()
        {
            Comments = new List<BcfImportComment>();
            IfcGuids = new List<string>();
            HiddenIfcGuids = new List<string>();
            AuthoringToolIds = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        public Guid TopicGuid { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string TopicType { get; set; }
        public string TopicStatus { get; set; }
        public string CreationAuthor { get; set; }
        public DateTime CreationDate { get; set; }
        public string AssignedTo { get; set; }
        public IList<BcfImportComment> Comments { get; private set; }
        public IList<string> IfcGuids { get; private set; }
        public IList<string> HiddenIfcGuids { get; private set; }
        public IDictionary<string, string> AuthoringToolIds { get; private set; }
        public bool DefaultVisibility { get; set; } = true;
        public bool HasSourceVisibility { get; set; }
        public byte[] Snapshot { get; set; }
        public string SourceFolder { get; set; }
        public string SourceFormatVersion { get; set; }
        public int SourceViewpointCount { get; set; }
        public bool HasUnsupportedOrthogonalCamera { get; set; }
        internal BcfCamera SourceCamera { get; set; }

        public Guid PilotElementId { get; set; }
        public DateTime PilotElementVersion { get; set; }
        public Guid ModelPartId { get; set; }
        public Guid RemarksFolderId { get; set; }
        public string PilotModelPartTransformation { get; set; }
        public string PilotModelPartTransformationDiagnostic { get; set; }
        public bool ObjectMatched { get; set; }
        public string MatchMessage { get; set; }
        public string PilotTypeName { get; set; }
        public string PilotTypeTitle { get; set; }

        public BcfImportChangeState ChangeState { get; set; }
        public string ChangeSummary { get; set; }
        public string ChangeDetails { get; set; }
        public string ComparisonSourceTitle { get; set; }
        public string ComparisonPilotTitle { get; set; }
        public string ComparisonSourceDescription { get; set; }
        public string ComparisonPilotDescription { get; set; }
        // Only append-only BCF comments may be selected for an update.
        public bool CanUpdateComments { get; set; }
        public bool CanUpdateText { get; set; }
        public bool PendingTitleChange { get; set; }
        public bool PendingDescriptionChange { get; set; }
        public int PendingBcfComments { get; set; }
        public bool DuplicateDetected { get; set; }
        public Guid ExistingPilotIssueId { get; set; }
        public string ExistingPilotIssueTitle { get; set; }

        // Пространственные данные штатного замечания Pilot, подготовленные при импорте.
        public string PilotPlacementXml { get; set; }
        public string PilotCameraPositionXml { get; set; }
        public string PilotImageXml { get; set; }
    }
}
