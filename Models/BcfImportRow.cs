using System.ComponentModel;

namespace PilotBcfExchange.Models
{
    public sealed class BcfImportRow : INotifyPropertyChanged
    {
        private bool _isSelected;
        private bool _isUpdateSelected;
        private bool _isTextSelected;

        public BcfImportRow(BcfImportTopic topic)
        {
            Topic = topic;
            _isSelected = topic.ObjectMatched && !topic.DuplicateDetected;
        }

        public BcfImportTopic Topic { get; private set; }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                // В 1.2.9.0 существующие Topic показываются только для анализа.
                // Их нельзя отправить на создание или принять за доступные к обновлению.
                // Never allow an unbound BIM remark to be created. The 26.19
                // RemarksViewModel crashes on records without a valid BIM link.
                if (!CanCreate && value)
                {
                    _isSelected = false;
                    OnPropertyChanged("IsSelected");
                    return;
                }
                if (_isSelected == value)
                    return;
                _isSelected = value;
                OnPropertyChanged("IsSelected");
            }
        }

        public bool IsUpdateSelected
        {
            get { return _isUpdateSelected; }
            set
            {
                var selected = value && CanUpdateComments;
                if (_isUpdateSelected == selected) return;
                _isUpdateSelected = selected;
                OnPropertyChanged("IsUpdateSelected");
            }
        }

        public bool IsTextSelected
        {
            get { return _isTextSelected; }
            set
            {
                var selected = value && CanUpdateText;
                if (_isTextSelected == selected) return;
                _isTextSelected = selected;
                OnPropertyChanged("IsTextSelected");
            }
        }

        public bool CanCreate { get { return !Topic.DuplicateDetected && Topic.ObjectMatched &&
                                              Topic.PilotElementId != System.Guid.Empty &&
                                              Topic.RemarksFolderId != System.Guid.Empty; } }
        public bool CanUpdateText { get { return Topic.DuplicateDetected && Topic.CanUpdateText; } }
        public bool CanUpdateComments { get { return Topic.DuplicateDetected && Topic.CanUpdateComments; } }
        public string Title { get { return Topic.Title; } }
        public string TopicType { get { return Topic.TopicType; } }
        public string TopicStatus { get { return Topic.TopicStatus; } }
        public string AssignedTo { get { return Topic.AssignedTo; } }
        public int CommentsCount { get { return Topic.Comments.Count; } }
        public string IfcGuid { get { return Topic.IfcGuids.Count == 0 ? string.Empty : Topic.IfcGuids[0]; } }
        public string Match { get { return Topic.MatchMessage; } }
        public string PilotType { get { return Topic.PilotTypeTitle; } }
        public string ChangeStateText
        {
            get
            {
                switch (Topic.ChangeState)
                {
                    case BcfImportChangeState.New: return "Новое";
                    case BcfImportChangeState.Changed: return "Есть изменения";
                    case BcfImportChangeState.Unchanged: return "Без изменений";
                    case BcfImportChangeState.Conflict: return "Конфликт";
                    default: return "Требует сверки";
                }
            }
        }
        public string ChangeSummary { get { return Topic.ChangeSummary ?? string.Empty; } }
        public string Duplicate
        {
            get
            {
                if (!Topic.DuplicateDetected)
                    return string.Empty;
                return string.IsNullOrWhiteSpace(Topic.ExistingPilotIssueTitle)
                    ? "Уже импортировано"
                    : "Уже есть: " + Topic.ExistingPilotIssueTitle;
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged(string name)
        {
            var handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
