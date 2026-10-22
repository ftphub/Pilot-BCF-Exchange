using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ascon.Pilot.Bim.SDK;
using Ascon.Pilot.Bim.SDK.ModelViewer;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.Services
{
    /// <summary>
    /// Создаёт отдельный снимок 960x540 для каждого замечания: временно выделяет
    /// связанные BIM-элементы и приближает их в сцене Pilot. После снимка исходные
    /// выделение и камера пользователя восстанавливаются.
    /// </summary>
    internal sealed class FocusedSnapshotCaptureService
    {
        private readonly IModelViewer _modelViewer;

        public FocusedSnapshotCaptureService(IModelViewer modelViewer)
        {
            _modelViewer = modelViewer;
        }

        public async Task<FocusedSnapshotCaptureResult> CaptureAsync(
            IEnumerable<PilotIssueData> issues,
            int width,
            int height)
        {
            var result = new FocusedSnapshotCaptureResult();
            var originalSelection = _modelViewer.GetSelection().ToList();
            var originalCamera = _modelViewer.GetCameraPosition();
            var displaySettings = _modelViewer.GetDisplaySettings();
            bool? originalCameraAnimation = null;

            try
            {
                // Отключаем анимацию камеры, чтобы снимок каждого замечания был воспроизводимым.
                // Иначе MakeScreenshot может захватить промежуточный кадр анимации.
                if (displaySettings != null && displaySettings.ModelViewerCommonSettings != null)
                {
                    originalCameraAnimation = displaySettings.ModelViewerCommonSettings.UseCameraAnimation;
                    if (originalCameraAnimation.Value)
                    {
                        displaySettings.ModelViewerCommonSettings.UseCameraAnimation = false;
                        _modelViewer.SetDisplaySettings(displaySettings);
                    }
                }

                foreach (var issue in issues)
                {
                    if (issue == null || issue.ModelPartId == Guid.Empty || issue.PilotElementIds.Count == 0)
                        continue;

                    SnapshotPayload existingSnapshot;
                    if (issue.SourceBcfTopicGuid != Guid.Empty &&
                        ViewpointParser.TryDecodeSnapshot(issue.RawSnapshot, out existingSnapshot))
                        continue;

                    var ids = issue.PilotElementIds
                        .Distinct()
                        .Select(x => (IModelElementId)new ModelElementId(x, issue.ModelPartId))
                        .ToList();

                    if (ids.Count == 0)
                        continue;

                    try
                    {
                        _modelViewer.ClearSelection();
                        _modelViewer.Select(ids);
                        _modelViewer.FitToView(ids);

                        // Анимация уже отключена, но даём рендереру немного времени,
                        // чтобы применить выделение и кадрирование до создания снимка.
                        await Task.Delay(120);

                        var bytes = _modelViewer.MakeScreenshot(width, height);
                        if (bytes != null && bytes.Length > 0)
                        {
                            result.Snapshots[issue.Id] = bytes;
                            result.CapturedTopics++;
                        }
                        else
                        {
                            result.Warnings.Add(
                                "Для замечания «" + issue.Title + "» Pilot вернул пустой снимок после фокусировки на объекте.");
                        }
                    }
                    catch (Exception ex)
                    {
                        result.Warnings.Add(
                            "Не удалось сформировать снимок объекта для замечания «" + issue.Title + "»: " + ex.Message);
                    }
                }
            }
            finally
            {
                // Сначала восстанавливаем настройки отображения пользователя, затем камеру и выделение.
                try
                {
                    if (originalCameraAnimation.HasValue &&
                        displaySettings != null &&
                        displaySettings.ModelViewerCommonSettings != null)
                    {
                        displaySettings.ModelViewerCommonSettings.UseCameraAnimation = originalCameraAnimation.Value;
                        _modelViewer.SetDisplaySettings(displaySettings);
                    }
                }
                catch
                {
                    // Ошибка восстановления настройки отображения не должна отменять уже выполненный экспорт.
                }

                // После экспорта не оставляем сцену Pilot в изменённом состоянии.
                try
                {
                    if (originalCamera != null)
                        _modelViewer.SetCameraPosition(originalCamera);
                }
                catch
                {
                    // Ошибка восстановления камеры не должна делать уже созданный BCF недействительным.
                }

                try
                {
                    _modelViewer.ClearSelection();
                    if (originalSelection.Count > 0)
                        _modelViewer.Select(originalSelection);
                }
                catch
                {
                    // По той же причине ошибка восстановления выделения не должна прерывать экспорт.
                }

                await Task.Delay(100);
            }

            return result;
        }
    }

    internal sealed class FocusedSnapshotCaptureResult
    {
        public FocusedSnapshotCaptureResult()
        {
            Snapshots = new Dictionary<Guid, byte[]>();
            Warnings = new List<string>();
        }

        public IDictionary<Guid, byte[]> Snapshots { get; }
        public int CapturedTopics { get; set; }
        public IList<string> Warnings { get; }
    }
}
