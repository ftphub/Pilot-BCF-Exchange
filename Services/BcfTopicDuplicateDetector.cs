using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ascon.Pilot.SDK;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    internal sealed class BcfTopicDuplicateDetector
    {
        private readonly PilotIssueReader _issueReader;

        public BcfTopicDuplicateDetector(IObjectsRepository repository, IMessagesRepository messagesRepository)
        {
            _issueReader = new PilotIssueReader(repository, messagesRepository);
        }

        public async Task MarkDuplicatesAsync(Guid modelId, IEnumerable<BcfImportTopic> topics)
        {
            var topicList = topics == null ? new List<BcfImportTopic>() : topics.ToList();
            foreach (var topic in topicList)
            {
                topic.DuplicateDetected = false;
                topic.ExistingPilotIssueId = Guid.Empty;
                topic.ExistingPilotIssueTitle = string.Empty;
                topic.ChangeState = BcfImportChangeState.New;
                topic.ChangeSummary = "Новое замечание";
                topic.ChangeDetails = "Topic GUID отсутствует в Pilot.";
            }

            if (topicList.Count == 0)
                return;

            var existing = await _issueReader.LoadForTopicsAsync(modelId,
                new HashSet<Guid>(topicList.Where(x => x.TopicGuid != Guid.Empty).Select(x => x.TopicGuid))).ConfigureAwait(false);
            var index = new Dictionary<Guid, PilotIssueData>();

            foreach (var issue in existing.Issues)
            {
                // Для замечания, созданного непосредственно в Pilot, BCF Topic GUID
                // при экспорте равен идентификатору самого замечания.
                if (issue.Id != Guid.Empty && !index.ContainsKey(issue.Id))
                    index.Add(issue.Id, issue);

                // Для замечания, ранее импортированного из BCF, сохраняем исходный
                // Topic GUID. Это позволяет распознавать дубль после полного цикла
                // Renga -> Pilot -> Renga -> Pilot.
                if (issue.SourceBcfTopicGuid != Guid.Empty && !index.ContainsKey(issue.SourceBcfTopicGuid))
                    index.Add(issue.SourceBcfTopicGuid, issue);
            }

            foreach (var topic in topicList)
            {
                PilotIssueData existingIssue;
                if (topic.TopicGuid == Guid.Empty || !index.TryGetValue(topic.TopicGuid, out existingIssue))
                    continue;

                topic.DuplicateDetected = true;
                topic.ExistingPilotIssueId = existingIssue.Id;
                topic.ExistingPilotIssueTitle = existingIssue.Title;
                BcfTopicChangeDetector.Analyze(topic, existingIssue);
            }
        }
    }
}
