using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PilotBcfExchange.Models
{
    public sealed class IssueRow : INotifyPropertyChanged
    {
        private bool _isSelected = false;

        public IssueRow(PilotIssueData issue)
        {
            Issue = issue;
        }

        public PilotIssueData Issue { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;

                _isSelected = value;
                OnPropertyChanged();
            }
        }

        public string Title => Issue.Title;
        public string TypeTitle => Issue.TypeTitle;
        public string Status => Issue.Status;
        public string Author => Issue.CreationAuthor;
        public string AssignedTo => Issue.AssignedTo;
        public int CommentsCount => Issue.Comments.Count;
        public int ObjectsCount => Issue.PilotElementIds.Count + Issue.DirectIfcGuids.Count;

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
