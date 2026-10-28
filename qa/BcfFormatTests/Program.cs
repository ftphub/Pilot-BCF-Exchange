using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using PilotBcfExchange.Services;

namespace PilotBcfExchange.Tests
{
    internal static class Program
    {
        private static readonly string Topic = "d99d7408-4027-4407-83ee-1423880ab214";
        private const string IfcGuid = "2Nv7q6lYHDPpyKsZkLxX4z";

        private static int Main()
        {
            try
            {
                Check("2.1", false);
                Check("3.0", true);
                Console.WriteLine("PASS: BCF XML 2.1 and 3.0 reader tests");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        private static void Check(string version, bool v30)
        {
            var temporaryFile = Path.Combine(Path.GetTempPath(), "pilot-bcf-format-" + Guid.NewGuid().ToString("N") + ".bcf");
            try
            {
                using (var archive = ZipFile.Open(temporaryFile, ZipArchiveMode.Create))
                {
                    Add(archive, "bcf.version", "<Version VersionId=\"" + version + "\"/>");
                    var body = "<Comment Guid=\"c51d9a51-9e80-4ffb-a8ec-7a44c79fa911\"><Date>2026-10-20T12:00:00Z</Date><Author>Test</Author><Comment>Hello from BCF</Comment></Comment>";
                    var viewpoint = v30 ?
                        "<Viewpoints><ViewPoint Guid=\"fd6fb23b-66cb-4cd3-928f-82e0b8b77c00\"><Viewpoint>viewpoint.bcfv</Viewpoint><Snapshot>snap.png</Snapshot></ViewPoint></Viewpoints>" :
                        "<Viewpoints Guid=\"fd6fb23b-66cb-4cd3-928f-82e0b8b77c00\"><Viewpoint>viewpoint.bcfv</Viewpoint><Snapshot>snap.png</Snapshot></Viewpoints>";
                    var markup = v30 ?
                        "<Markup><Topic Guid=\"" + Topic + "\" TopicType=\"Issue\" TopicStatus=\"Open\"><Title>Example</Title><CreationDate>2026-10-20T12:00:00Z</CreationDate><CreationAuthor>Test</CreationAuthor><Comments>" + body + "</Comments>" + viewpoint + "</Topic></Markup>" :
                        "<Markup><Topic Guid=\"" + Topic + "\"><Title>Example</Title></Topic>" + body + viewpoint + "</Markup>";
                    Add(archive, Topic + "/markup.bcf", markup);
                    Add(archive, Topic + "/viewpoint.bcfv", "<VisualizationInfo Guid=\"fd6fb23b-66cb-4cd3-928f-82e0b8b77c00\"><Components><Selection><Component IfcGuid=\"" + IfcGuid + "\"/></Selection></Components><PerspectiveCamera><CameraViewPoint><X>0</X><Y>0</Y><Z>10</Z></CameraViewPoint><CameraDirection><X>0</X><Y>0</Y><Z>-1</Z></CameraDirection><CameraUpVector><X>0</X><Y>1</Y><Z>0</Z></CameraUpVector><FieldOfView>60</FieldOfView><AspectRatio>1.7777777777777777</AspectRatio></PerspectiveCamera></VisualizationInfo>");
                    Add(archive, Topic + "/snap.png", "mock-image");
                }
                var result = new BcfImportReader().Read(temporaryFile);
                Require(result.Count == 1, "Expected one topic");
                var t = result[0];
                Require(t.SourceFormatVersion == version, "Version mismatch");
                Require(t.SourceViewpointCount == 1, "Viewpoint hierarchy mismatch");
                Require(t.TopicGuid.ToString("D") == Topic, "GUID mismatch");
                Require(t.Comments.Count == 1 && t.Comments[0].Text == "Hello from BCF", "Comment mismatch");
                Require(t.IfcGuids.Count == 1 && t.IfcGuids[0] == IfcGuid, "IFC selection mismatch");
                Require(t.SourceCamera != null, "Perspective camera was not read");
                Require(t.Snapshot != null, "Snapshot was not read");
            }
            finally
            {
                if (File.Exists(temporaryFile)) File.Delete(temporaryFile);
            }
        }

        private static void Add(ZipArchive archive, string name, string xml)
        {
            var entry = archive.CreateEntry(name);
            using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false))) writer.Write(xml);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
