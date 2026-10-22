using System;
using System.Collections.Generic;
using System.Linq;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    internal static class BcfCommentSyncGuard
    {
        public static bool HasConflictingHistory(BcfImportTopic incoming, PilotIssueData existing)
        {
            if (incoming == null || existing == null) return true;
            var sourceIds = new HashSet<Guid>(existing.InitialBcfCommentGuids);
            foreach (var id in existing.BcfCommentIdsByPilotMessageId.Values)
                sourceIds.Add(id);
            var incomingIds = new HashSet<Guid>(incoming.Comments
                .Where(c => c.Id != Guid.Empty).Select(c => c.Id));
            // Append-only mode cannot resolve deleted GUIDs.
            if (sourceIds.Except(incomingIds).Any()) return true;
            var pilotByGuid = existing.Comments.Where(c => c.Id != Guid.Empty)
                .GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
            foreach (var comment in incoming.Comments)
            {
                PilotCommentData pilot;
                if (comment.Id != Guid.Empty && pilotByGuid.TryGetValue(comment.Id, out pilot) &&
                    !string.Equals(BcfChangeSnapshot.Clean(comment.Text),
                        BcfChangeSnapshot.Clean(pilot.Text), StringComparison.Ordinal))
                    return true; // source comment edited in BCF; never mark it applied.
            }
            return false;
        }
    }
}
