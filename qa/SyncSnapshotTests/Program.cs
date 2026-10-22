using System;
using System.Collections.Generic;
using System.Linq;
using PilotBcfExchange.Models;
using PilotBcfExchange.Services;

namespace PilotBcfExchange.Tests
{
    internal static class Program
    {
        private static int _passed;

        private static void Main()
        {
            Run("new", TestNew);
            Run("unchanged", TestUnchanged);
            Run("status change", TestStatus);
            Run("new BCF comment", TestNewComment);
            Run("title conflict", TestConflict);
            Run("legacy unknown", TestLegacy);
            Run("order insensitive selection", TestSelectionOrder);
            Run("metadata roundtrip", TestMetadataRoundtrip);
            Run("applied comment mapping", TestAppliedCommentMapping);
            Run("comments-only baseline", TestCommentsOnlyBaseline);
            Run("migrate already applied comments", TestAlreadyAppliedComments);
            Run("reject edited BCF comment", TestRejectEditedComment);
            Run("reject deleted BCF comment", TestRejectDeletedComment);
            Run("title update without conflict", TestTitleUpdateWithoutConflict);
            Run("description update without conflict", TestDescriptionUpdateWithoutConflict);
            Run("description conflict", TestDescriptionConflict);
            Run("title conflict blocks text", TestConflictBlocksText);
            Run("text baseline partial update", TestPartialTextBaseline);
            Run("missing description history", TestDescriptionMissingHistory);
            Run("resolution: accept BCF title", TestResolutionAcceptBcf);
            Run("resolution: keep Pilot title", TestResolutionKeepPilot);
            Run("resolution: skip all blocked", TestResolutionSkipAll);
            Run("resolution: stale pilot blocked", TestResolutionStalePilot);
            Run("resolution: missing history blocked", TestResolutionNoHistory);
            Run("resolution: corrupt baseline blocked", TestResolutionBadFingerprint);
            Run("resolution: unchanged field blocked", TestResolutionUnchangedField);
            Run("resolution: wrong target blocked", TestResolutionWrongTarget);
            Run("resolution: partial description selection", TestResolutionPartialDescription);
            Run("resolution: missing description source", TestResolutionMissingDescription);
            Console.WriteLine("PASS: " + _passed + " tests");
        }

        private static BcfImportTopic Topic()
        {
            var result = new BcfImportTopic {
                TopicGuid = Guid.Parse("e45a31d6-929a-4bd3-aa90-c8964e0613d9"),
                Title = "Окно 1", Description = "Проверить окно", TopicStatus = "Открыто",
                AssignedTo = "Architect", CreationAuthor = "Engineer", HasSourceVisibility = true,
                Snapshot = new byte[] { 1, 2, 3, 4 }
            };
            result.IfcGuids.Add("3ltxEaMOD0M9EdWu7tsHp5");
            result.Comments.Add(new BcfImportComment {
                Id = Guid.Parse("8c2e34aa-5f9a-492a-8f13-7f101257c201"),
                Author = "Author", Date = new DateTime(2026, 10, 19, 9, 0, 0, DateTimeKind.Utc),
                Text = "Нужны размеры"
            });
            return result;
        }

        private static PilotIssueData Existing(BcfImportTopic source)
        {
            var issue = new PilotIssueData { Id = Guid.NewGuid(), Title = source.Title, LocalDescription = source.Description, SourceBcfTopicGuid = source.TopicGuid };
            if (!BcfRoundtripMetadata.TryRead(BcfRoundtripMetadata.Create(source), issue))
                throw new Exception("metadata not parsed");
            return issue;
        }

        private static BcfTextResolutionRequest Resolution(BcfImportTopic incoming, PilotIssueData pilot,
            TextResolutionChoice titleChoice, TextResolutionChoice descriptionChoice = TextResolutionChoice.Skip)
        {
            incoming.DuplicateDetected = true;
            incoming.ExistingPilotIssueId = pilot.Id;
            return new BcfTextResolutionRequest {
                Topic = incoming, TitleChoice = titleChoice, DescriptionChoice = descriptionChoice,
                ExpectedPilotTitle = pilot.Title,
                ExpectedPilotDescription = pilot.LocalDescription,
                ExpectedSourceTitle = pilot.SourceBcfTitle,
                ExpectedSourceDescription = pilot.SourceBcfDescription
            };
        }

        private static void TestResolutionAcceptBcf()
        {
            var pilot = Existing(Topic());
            pilot.Title = "Окно Pilot";
            var incoming = Topic(); incoming.Title = "Окно Renga";
            var request = Resolution(incoming, pilot, TextResolutionChoice.AcceptBcf);
            BcfTextConflictResolution.Validate(request, pilot);
            var metadata = BcfRoundtripMetadata.WithAppliedText(pilot.RawBcfMetadata, incoming, true, false);
            var reloaded = new PilotIssueData();
            Require(BcfRoundtripMetadata.TryRead(metadata, reloaded), "bad updated metadata");
            Require(reloaded.SourceBcfTitle == incoming.Title, "title baseline not advanced");
            Require(reloaded.SourceBcfDescription == pilot.SourceBcfDescription, "description baseline altered");
        }

        private static void TestResolutionKeepPilot()
        {
            var pilot = Existing(Topic()); pilot.Title = "Редакция Pilot";
            var incoming = Topic(); incoming.Title = "Редакция Renga";
            BcfTextConflictResolution.Validate(Resolution(incoming, pilot, TextResolutionChoice.KeepPilot), pilot);
            // KeepPilot must NOT use a writeTitle flag when saving, but advances source baseline.
            var metadata = BcfRoundtripMetadata.WithAppliedText(pilot.RawBcfMetadata, incoming, true, false);
            var reloaded = new PilotIssueData();
            BcfRoundtripMetadata.TryRead(metadata, reloaded);
            Require(reloaded.SourceBcfTitle == incoming.Title && pilot.Title == "Редакция Pilot", "keep-Pilot semantics lost");
        }

        private static void TestResolutionSkipAll()
        {
            var pilot = Existing(Topic()); var incoming = Topic(); incoming.Title = "Новое Renga";
            var request = Resolution(incoming, pilot, TextResolutionChoice.Skip);
            ExpectRefusal(request, pilot);
        }

        private static void TestResolutionStalePilot()
        {
            var pilot = Existing(Topic()); var incoming = Topic(); incoming.Title = "Новое Renga";
            var request = Resolution(incoming, pilot, TextResolutionChoice.AcceptBcf);
            pilot.Title = "Правка после открытия окна";
            ExpectRefusal(request, pilot);
        }

        private static void TestResolutionNoHistory()
        {
            var pilot = Existing(Topic()); var incoming = Topic(); incoming.Title = "Новое Renga";
            var request = Resolution(incoming, pilot, TextResolutionChoice.AcceptBcf);
            pilot.SourceBcfSnapshot.Clear();
            ExpectRefusal(request, pilot);
        }

        private static void TestResolutionBadFingerprint()
        {
            var pilot = Existing(Topic()); var incoming = Topic(); incoming.Title = "Новое Renga";
            var request = Resolution(incoming, pilot, TextResolutionChoice.AcceptBcf);
            pilot.SourceBcfSnapshot["Title"] = new string('0', 64);
            ExpectRefusal(request, pilot);
        }

        private static void TestResolutionUnchangedField()
        {
            var pilot = Existing(Topic()); var incoming = Topic();
            var request = Resolution(incoming, pilot, TextResolutionChoice.AcceptBcf);
            ExpectRefusal(request, pilot);
        }

        private static void TestResolutionPartialDescription()
        {
            var pilot = Existing(Topic()); pilot.LocalDescription = "Описание, изменённое в Pilot";
            var incoming = Topic(); incoming.Title = "Новое название";
            incoming.Description = "Новое описание в BCF";
            var request = Resolution(incoming, pilot, TextResolutionChoice.Skip, TextResolutionChoice.AcceptBcf);
            BcfTextConflictResolution.Validate(request, pilot);
            var metadata = BcfRoundtripMetadata.WithAppliedText(pilot.RawBcfMetadata, incoming, false, true);
            var reloaded = new PilotIssueData();
            BcfRoundtripMetadata.TryRead(metadata, reloaded);
            Require(reloaded.SourceBcfTitle == pilot.SourceBcfTitle, "skipped title baseline updated");
            Require(reloaded.SourceBcfDescription == incoming.Description, "description baseline not advanced");
        }

        private static void TestResolutionMissingDescription()
        {
            var pilot = Existing(Topic()); var incoming = Topic(); incoming.Description = "Новое описание";
            var request = Resolution(incoming, pilot, TextResolutionChoice.Skip, TextResolutionChoice.AcceptBcf);
            pilot.SourceBcfDescription = null;
            request.ExpectedSourceDescription = null;
            ExpectRefusal(request, pilot);
        }

        private static void TestResolutionWrongTarget()
        {
            var pilot = Existing(Topic()); var incoming = Topic(); incoming.Title = "Новое Renga";
            var request = Resolution(incoming, pilot, TextResolutionChoice.AcceptBcf);
            incoming.ExistingPilotIssueId = Guid.NewGuid();
            ExpectRefusal(request, pilot);
        }

        private static void ExpectRefusal(BcfTextResolutionRequest request, PilotIssueData pilot)
        {
            try { BcfTextConflictResolution.Validate(request, pilot); }
            catch (InvalidOperationException) { return; }
            throw new Exception("Expected fail-closed refusal");
        }

        private static void TestNew()
        {
            var topic = Topic();
            BcfTopicChangeDetector.Analyze(topic, null);
            Require(topic.ChangeState == BcfImportChangeState.New, "expected new");
        }

        private static void TestUnchanged()
        {
            var topic = Topic();
            BcfTopicChangeDetector.Analyze(topic, Existing(Topic()));
            Require(topic.ChangeState == BcfImportChangeState.Unchanged, "expected unchanged");
        }

        private static void TestStatus()
        {
            var topic = Topic(); var previous = Existing(Topic());
            topic.TopicStatus = "Решено";
            BcfTopicChangeDetector.Analyze(topic, previous);
            Require(topic.ChangeState == BcfImportChangeState.Changed, "expected changed");
            Require(topic.ChangeSummary.Contains("Статус"), "status not detected");
        }

        private static void TestNewComment()
        {
            var topic = Topic(); var previous = Existing(Topic());
            topic.Comments.Add(new BcfImportComment {
                Id = Guid.NewGuid(), Author = "Author", Text = "Новый комментарий",
                Date = new DateTime(2026, 10, 19, 9, 30, 0, DateTimeKind.Utc)
            });
            BcfTopicChangeDetector.Analyze(topic, previous);
            Require(topic.ChangeState == BcfImportChangeState.Changed, "expected changed");
            Require(topic.ChangeSummary.Contains("Комментарии"), "comment change not detected");
        }

        private static void TestConflict()
        {
            var topic = Topic(); var previous = Existing(Topic());
            previous.Title = "Окно Pilot";
            topic.Title = "Окно Renga";
            BcfTopicChangeDetector.Analyze(topic, previous);
            Require(topic.ChangeState == BcfImportChangeState.Conflict, "expected conflict");
        }

        private static void TestLegacy()
        {
            var topic = Topic(); var old = new PilotIssueData { Id = Guid.NewGuid(), Title = topic.Title };
            BcfTopicChangeDetector.Analyze(topic, old);
            Require(topic.ChangeState == BcfImportChangeState.Unknown, "expected unknown");
        }

        private static void TestSelectionOrder()
        {
            var a = Topic(); a.IfcGuids.Add("3ltxEaMOD0M9EdWu7tsHp4");
            var b = Topic(); b.IfcGuids.Insert(0, "3ltxEaMOD0M9EdWu7tsHp4");
            Require(BcfChangeSnapshot.Create(a)["Selection"] == BcfChangeSnapshot.Create(b)["Selection"],
                "selection order caused false diff");
        }

        private static void TestMetadataRoundtrip()
        {
            var original = Topic(); var read = new PilotIssueData();
            var text = BcfRoundtripMetadata.Create(original);
            Require(text.StartsWith("BCF Topic GUID:"), "legacy prefix lost");
            Require(BcfRoundtripMetadata.TryRead(text, read), "cannot read metadata");
            Require(read.SourceBcfTopicGuid == original.TopicGuid, "original GUID lost");
            Require(read.SourceBcfSnapshot.Count == 9, "incomplete snapshots");
            Require(read.SourceBcfTitle == original.Title, "source title lost");
        }

        private static void TestAppliedCommentMapping()
        {
            var topic = Topic(); var old = BcfRoundtripMetadata.Create(topic);
            var pilotId = Guid.Parse("24c2745e-99b9-4e42-84f4-e46b4fc8553d");
            var bcfId = Guid.Parse("42fabd6a-4fc6-42b9-859e-f5c5366f66b2");
            var map = new Dictionary<Guid, Guid> { { pilotId, bcfId } };
            var written = BcfRoundtripMetadata.WithAppliedComments(old, map, null);
            var read = new PilotIssueData();
            Require(BcfRoundtripMetadata.TryRead(written, read), "cannot read updated metadata");
            Require(read.BcfCommentIdsByPilotMessageId[pilotId] == bcfId, "BCF/Pilot mapping lost");
            Require(read.SourceBcfTopicGuid == topic.TopicGuid, "topic GUID mutated");
            Require(read.SourceBcfSnapshot["Title"] == BcfChangeSnapshot.Create(topic)["Title"],
                "title baseline changed");
            // Repeating a write MUST replace the ledger, not append duplicate rows.
            var again = BcfRoundtripMetadata.WithAppliedComments(written, map, null);
            Require(again.Split(new[] { BcfRoundtripMetadata.AppliedCommentMapPrefix }, StringSplitOptions.None).Length == 2,
                "duplicate ledger rows");
        }

        private static void TestCommentsOnlyBaseline()
        {
            var before = Topic();
            var after = Topic();
            after.Comments.Add(new BcfImportComment { Id = Guid.NewGuid(), Text = "Additional" });
            var old = BcfRoundtripMetadata.Create(before);
            var hash = BcfChangeSnapshot.Create(after)["Comments"];
            var written = BcfRoundtripMetadata.WithAppliedComments(old, new Dictionary<Guid, Guid>(), hash);
            var read = new PilotIssueData();
            Require(BcfRoundtripMetadata.TryRead(written, read), "updated snapshot unreadable");
            Require(read.SourceBcfSnapshot["Comments"] == hash, "comments hash not applied");
            foreach (var field in BcfChangeSnapshot.Create(before).Keys.Where(x => x != "Comments"))
                Require(read.SourceBcfSnapshot[field] == BcfChangeSnapshot.Create(before)[field],
                    "unexpected field mutation: " + field);
        }

        private static void TestAlreadyAppliedComments()
        {
            var earlier = Topic();
            var updated = Topic();
            var addedGuid = Guid.Parse("992c9b7d-024b-4a2c-94ad-b3fef2cc32ea");
            updated.Comments.Add(new BcfImportComment { Id = addedGuid, Text = "Already in chat" });
            var existing = Existing(earlier);
            existing.Comments.Add(new PilotCommentData { Id = earlier.Comments[0].Id, Text = earlier.Comments[0].Text });
            existing.Comments.Add(new PilotCommentData { Id = addedGuid, Text = "Already in chat" });
            BcfTopicChangeDetector.Analyze(updated, existing);
            Require(updated.ChangeState == BcfImportChangeState.Changed, "expected stale baseline");
            Require(updated.CanUpdateComments, "metadata-only confirmation blocked");
            Require(updated.PendingBcfComments == 0, "unexpected pending comment");
        }

        private static void TestRejectEditedComment()
        {
            var topic = Topic(); var existing = Existing(topic);
            existing.Comments.Add(new PilotCommentData { Id = topic.Comments[0].Id, Text = topic.Comments[0].Text });
            topic.Comments[0].Text = "Modified externally";
            Require(BcfCommentSyncGuard.HasConflictingHistory(topic, existing), "edit not detected");
        }

        private static void TestRejectDeletedComment()
        {
            var topic = Topic(); var existing = Existing(topic);
            topic.Comments.Clear();
            Require(BcfCommentSyncGuard.HasConflictingHistory(topic, existing), "deletion not detected");
        }

        private static void TestTitleUpdateWithoutConflict()
        {
            var t = Topic(); var existing = Existing(Topic());
            t.Title = "Окно 2";
            BcfTopicChangeDetector.Analyze(t, existing);
            Require(t.CanUpdateText && t.PendingTitleChange && !t.PendingDescriptionChange,
                "title-only update should be allowed");
        }

        private static void TestDescriptionUpdateWithoutConflict()
        {
            var t = Topic(); var existing = Existing(Topic());
            t.Description = "Доработать окно";
            BcfTopicChangeDetector.Analyze(t, existing);
            Require(t.CanUpdateText && t.PendingDescriptionChange && !t.PendingTitleChange,
                "description-only update should be allowed");
        }

        private static void TestDescriptionConflict()
        {
            var t = Topic(); var existing = Existing(Topic());
            existing.LocalDescription = "Изменено в Pilot";
            t.Description = "Изменено в Renga";
            BcfTopicChangeDetector.Analyze(t, existing);
            Require(t.ChangeState == BcfImportChangeState.Conflict && !t.CanUpdateText,
                "description conflict must block update");
        }

        private static void TestConflictBlocksText()
        {
            var t = Topic(); var existing = Existing(Topic());
            existing.Title = "Локальное окно";
            t.Title = "Входящее окно";
            BcfTopicChangeDetector.Analyze(t, existing);
            Require(t.ChangeState == BcfImportChangeState.Conflict && !t.CanUpdateText,
                "title conflict must block update");
        }

        private static void TestPartialTextBaseline()
        {
            var source = Topic(); var incoming = Topic();
            incoming.Title = "Новое название";
            incoming.Description = "Новое описание";
            var original = BcfRoundtripMetadata.Create(source);
            var updated = BcfRoundtripMetadata.WithAppliedText(original, incoming, true, false);
            var parsed = new PilotIssueData();
            Require(BcfRoundtripMetadata.TryRead(updated, parsed), "cannot read updated metadata");
            Require(parsed.SourceBcfTitle == incoming.Title, "title was not updated");
            Require(parsed.SourceBcfDescription == source.Description, "description incorrectly advanced");
            Require(parsed.SourceBcfSnapshot["Title"] == BcfChangeSnapshot.Create(incoming)["Title"], "title hash not updated");
            Require(parsed.SourceBcfSnapshot["Description"] == BcfChangeSnapshot.Create(source)["Description"], "description hash advanced");
            Require(parsed.SourceBcfSnapshot["Comments"] == BcfChangeSnapshot.Create(source)["Comments"], "comments hash advanced");
        }

        private static void TestDescriptionMissingHistory()
        {
            var source = Topic(); var t = Topic(); var existing = Existing(source);
            existing.SourceBcfDescription = null;
            t.Description = "Новое описание";
            BcfTopicChangeDetector.Analyze(t, existing);
            Require(!t.CanUpdateText, "missing description baseline must block update");
        }

        private static void Run(string title, Action test)
        {
            test(); _passed++; Console.WriteLine("PASS: " + title);
        }
        private static void Require(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException(description);
        }
    }
}
