using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using Ascon.Pilot.Bim.SDK.ModelStorage;
using Ascon.Pilot.Bim.SDK.ModelViewer;
using Ascon.Pilot.SDK;
using Microsoft.Win32;
using PilotBcfExchange.Infrastructure;
using PilotBcfExchange.Models;
using PilotBcfExchange.Services;

namespace PilotBcfExchange.UI
{
    public partial class ExportWindow : Window
    {
        private readonly IModelViewer _modelViewer;
        private readonly IModelStorage _modelStorage;
        private readonly PilotIssueReader _issueReader;
        private readonly IObjectsRepository _objectsRepository;
        private readonly IMessagesRepository _messagesRepository;
        private readonly IObjectModifier _objectModifier;
        private readonly IMessageBuilder _messageBuilder;
        private string _projectName;
        private bool _isBusy;
        private bool _showDetails;

        public ExportWindow(
            IModelViewer modelViewer,
            IModelStorage modelStorage,
            IObjectsRepository objectsRepository,
            IMessagesRepository messagesRepository,
            IObjectModifier objectModifier,
            IMessageBuilder messageBuilder)
        {
            InitializeComponent();
            // Используем версию фактически загруженной DLL, а не текстовый номер окна.
            var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            var versionText = version == null ? "не определена" : version.ToString();
            VersionText.Text = "Версия плагина: " + versionText + "  •  BCF XML 2.1 / 3.0";
            Title = "Pilot BCF Exchange " + versionText;
            DarkThemeToggle.IsChecked = ThemeHelper.IsDark();
            ThemeHelper.Apply(this, DarkThemeToggle.IsChecked == true, false);

            _modelViewer = modelViewer;
            _modelStorage = modelStorage;
            _objectsRepository = objectsRepository;
            _messagesRepository = messagesRepository;
            _objectModifier = objectModifier;
            _messageBuilder = messageBuilder;
            _issueReader = new PilotIssueReader(objectsRepository, messagesRepository);
            Rows = new ObservableCollection<IssueRow>();
            DataContext = this;
        }

        public ObservableCollection<IssueRow> Rows { get; }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            await ReloadAsync();
        }

        private async void OnRefresh(object sender, RoutedEventArgs e)
        {
            await ReloadAsync();
        }

        private async Task ReloadAsync()
        {
            if (_isBusy)
                return;

            SetBusy(true, "Загрузка замечаний Pilot...");
            try
            {
                var result = await _issueReader.LoadAsync(_modelViewer.ModelId);
                _projectName = result.ProjectName;
                foreach (var oldRow in Rows)
                    oldRow.PropertyChanged -= OnSelectionChanged;
                Rows.Clear();
                foreach (var issue in result.Issues.OrderByDescending(x => x.CreationDate))
                {
                    var row = new IssueRow(issue);
                    row.PropertyChanged += OnSelectionChanged;
                    Rows.Add(row);
                }
                UpdateSelectionSummary();

                var status = "Загружено замечаний: " + Rows.Count + ".";
                if (result.Warnings.Count > 0)
                    status += " Предупреждения: " + string.Join("; ", result.Warnings);
                StatusText.Text = status;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Ошибка загрузки замечаний: " + ex.Message;
                MessageBox.Show(ex.ToString(), "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false, StatusText.Text);
            }
        }


        private void OnFilterChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (Rows == null) return;
            var text = (FilterTextBox.Text ?? string.Empty).Trim();
            var view = CollectionViewSource.GetDefaultView(Rows);
            if (view == null) return;
            view.Filter = item =>
            {
                var row = item as IssueRow;
                return row != null && (text.Length == 0 ||
                    ContainsText(row.Title, text) || ContainsText(row.Status, text) ||
                    ContainsText(row.Author, text) || ContainsText(row.AssignedTo, text));
            };
            view.Refresh();
            UpdateSelectionSummary();
        }

        private static bool ContainsText(string value, string fragment)
        {
            return !string.IsNullOrEmpty(value) &&
                value.IndexOf(fragment, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private IEnumerable<IssueRow> VisibleRows()
        {
            return IssuesGrid.Items.Cast<object>().OfType<IssueRow>();
        }

        // Показываем второстепенные данные только по запросу, чтобы заголовки были читаемыми.
        private void OnToggleDetails(object sender, RoutedEventArgs e)
        {
            _showDetails = !_showDetails;
            foreach (var index in new[] { 2, 3, 5 })
                IssuesGrid.Columns[index].Visibility = _showDetails ? Visibility.Visible : Visibility.Collapsed;
            DetailsButton.Content = _showDetails ? "Основные столбцы" : "Все столбцы";
            DetailsButton.ToolTip = _showDetails
                ? "Скрывает дополнительные столбцы и оставляет основной набор данных."
                : "Показывает дополнительные столбцы: тип, статус и ответственного.";
        }

        private void OnSelectionChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "IsSelected")
                UpdateSelectionSummary();
        }

        private void UpdateSelectionSummary()
        {
            SelectedCountText.Text = "Выбрано: " + Rows.Count(x => x.IsSelected) + " из " + Rows.Count +
                " · показано: " + VisibleRows().Count();
        }

        private void OnSelectAll(object sender, RoutedEventArgs e)
        {
            foreach (var row in VisibleRows())
                row.IsSelected = true;
        }

        private void OnClearSelection(object sender, RoutedEventArgs e)
        {
            foreach (var row in Rows)
                row.IsSelected = false;
        }


        private async void OnDiagnostics(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            var selected = Rows.Where(x => x.IsSelected).Select(x => x.Issue).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Выберите минимум одно штатное и/или импортированное замечание для сравнения.",
                    "Pilot BCF Exchange — диагностика", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Сохранить диагностику замечаний Pilot",
                Filter = "Текстовый файл (*.txt)|*.txt",
                DefaultExt = ".txt",
                AddExtension = true,
                FileName = "Pilot_BCF_Remark_Diagnostics_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt"
            };

            if (dialog.ShowDialog(this) != true)
                return;

            SetBusy(true, "Чтение сырых атрибутов замечаний...");
            try
            {
                var service = new RemarkDiagnosticService(_objectsRepository);
                var text = await service.BuildAsync(selected.Select(x => x.Id));
                text += RemarkDiagnosticService.FormatBcfMetadata(selected);
                File.WriteAllText(dialog.FileName, text, Encoding.UTF8);
                StatusText.Text = "Диагностика сохранена: " + selected.Count + " замечаний.";
                MessageBox.Show("Диагностика сохранена:\r\n" + dialog.FileName +
                                "\r\n\r\nПришлите этот .txt. Для сравнения лучше выбрать одно штатное замечание Pilot с привязкой и одно импортированное BCF-замечание.",
                    "Pilot BCF Exchange — диагностика", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Ошибка диагностики: " + ex.Message;
                MessageBox.Show(ex.ToString(), "Pilot BCF Exchange — диагностика", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false, StatusText.Text);
            }
        }


        private async void OnDeleteSelected(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            var selected = Rows.Where(x => x.IsSelected).Select(x => x.Issue).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(
                    "Выберите хотя бы одно замечание для удаления.",
                    "Pilot BCF Exchange — удаление",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            SetBusy(true, "Проверка выбранных замечаний...");
            try
            {
                var loader = new ObjectLoader(_objectsRepository);
                var candidates = new System.Collections.Generic.List<PilotIssueData>();
                var skipped = new System.Collections.Generic.List<string>();

                foreach (var issue in selected)
                {
                    var obj = await loader.LoadAsync(issue.Id);
                    if (obj == null || obj.Type == null || obj.ParentId == Guid.Empty)
                    {
                        skipped.Add(issue.Title);
                        continue;
                    }

                    var parent = await loader.LoadAsync(obj.ParentId);
                    var parentIsRemarksFolder = parent != null &&
                                                parent.Type != null &&
                                                string.Equals(
                                                    parent.Type.Name,
                                                    "bim_modelRemarksFolder",
                                                    StringComparison.OrdinalIgnoreCase);

                    var isViewPoint = string.Equals(
                        obj.Type.Name,
                        "bim_viewPoint",
                        StringComparison.OrdinalIgnoreCase);

                    // Удалять разрешаем любой объект замечания, который находится непосредственно
                    // в штатной папке bim_modelRemarksFolder. Это поддерживает как bim_modelIssue,
                    // так и другие типы замечаний конфигурации, но не позволяет удалить саму папку
                    // замечаний, часть модели или дочерний bim_viewPoint.
                    if (parentIsRemarksFolder && !isViewPoint)
                        candidates.Add(issue);
                    else
                        skipped.Add(issue.Title);
                }

                if (candidates.Count == 0)
                {
                    StatusText.Text = "Среди выбранных нет объектов, которые можно безопасно удалить как замечания.";
                    MessageBox.Show(
                        "Ни одно выбранное замечание не прошло проверку принадлежности к bim_modelRemarksFolder. Ничего не удалено.",
                        "Pilot BCF Exchange — удаление",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                var names = string.Join("\r\n", candidates.Take(20).Select(x => "• " + x.Title));
                if (candidates.Count > 20)
                    names += "\r\n• ... ещё " + (candidates.Count - 20);

                var message =
                    "Будут удалены выбранные замечания:\r\n\r\n" +
                    names +
                    "\r\n\r\nЗамечания будут перемещены в корзину Pilot. " +
                    "Это не перевод замечания в пользовательский статус «Удалено». Продолжить?";

                if (skipped.Count > 0)
                    message += "\r\n\r\nНе прошли проверку и будут пропущены: " + skipped.Count + ".";

                var confirmation = MessageBox.Show(
                    message,
                    "Pilot BCF Exchange — удалить замечания",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (confirmation != MessageBoxResult.Yes)
                {
                    StatusText.Text = "Удаление отменено.";
                    return;
                }

                foreach (var issue in candidates)
                    _objectModifier.DeleteById(issue.Id);
                _objectModifier.Apply();

                foreach (var issue in candidates)
                {
                    var row = Rows.FirstOrDefault(x => x.Issue.Id == issue.Id);
                    if (row != null)
                        Rows.Remove(row);
                }

                UpdateSelectionSummary();
                StatusText.Text = "Удалено замечаний: " + candidates.Count + ".";
                MessageBox.Show(
                    "Удалено замечаний: " + candidates.Count + "." +
                    (skipped.Count > 0 ? "\r\nПропущено: " + skipped.Count + "." : string.Empty),
                    "Pilot BCF Exchange — удаление",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Ошибка удаления: " + ex.Message;
                MessageBox.Show(
                    ex.ToString(),
                    "Pilot BCF Exchange — удаление",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false, StatusText.Text);
            }
        }


        private async void OnCleanupInvalidImports(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            var selected = Rows.Where(x => x.IsSelected).Select(x => x.Issue).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Выберите замечания, которые нужно проверить на некорректный импорт.",
                    "Pilot BCF Exchange — очистка", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SetBusy(true, "Проверка выбранных замечаний...");
            try
            {
                var loader = new ObjectLoader(_objectsRepository);
                var viewPointType = _objectsRepository.GetType("bim_viewPoint");
                var candidates = new System.Collections.Generic.List<PilotIssueData>();

                foreach (var issue in selected)
                {
                    var obj = await loader.LoadAsync(issue.Id);
                    if (obj == null || obj.Type == null ||
                        !string.Equals(obj.Type.Name, "bim_modelIssue", StringComparison.OrdinalIgnoreCase))
                        continue;

                    object objectIdValue;
                    var hasObjectLink = obj.Attributes != null &&
                                        obj.Attributes.TryGetValue("bimObjectId", out objectIdValue) &&
                                        objectIdValue != null &&
                                        !string.IsNullOrWhiteSpace(Convert.ToString(objectIdValue));
                    if (!hasObjectLink)
                        continue;

                    object placementValue;
                    var hasPlacement = obj.Attributes != null &&
                                       obj.Attributes.TryGetValue("placement", out placementValue) &&
                                       placementValue != null &&
                                       !string.IsNullOrWhiteSpace(Convert.ToString(placementValue));

                    var hasViewPoint = viewPointType != null && obj.TypesByChildren != null &&
                                       obj.TypesByChildren.Any(x => x.Value == viewPointType.Id);

                    if (!hasPlacement || !hasViewPoint)
                        candidates.Add(issue);
                }

                if (candidates.Count == 0)
                {
                    StatusText.Text = "Среди выбранных не найдено неполных BIM-замечаний.";
                    MessageBox.Show("Среди выбранных замечаний нет объектов с BIM-привязкой, у которых отсутствует placement или bim_viewPoint. Ничего не удалено.",
                        "Pilot BCF Exchange — очистка", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var names = string.Join("\r\n", candidates.Take(20).Select(x => "• " + x.Title));
                if (candidates.Count > 20)
                    names += "\r\n• ... ещё " + (candidates.Count - 20);

                var confirmation = MessageBox.Show(
                    "Будут удалены только выбранные неполные BIM-замечания, у которых есть ссылка на объект, но отсутствует placement и/или bim_viewPoint.\r\n\r\n" +
                    names +
                    "\r\n\r\nУдаление выполняется штатно через Pilot SDK. Продолжить?",
                    "Pilot BCF Exchange — очистка некорректных импортов",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (confirmation != MessageBoxResult.Yes)
                {
                    StatusText.Text = "Очистка отменена.";
                    return;
                }

                foreach (var issue in candidates)
                    _objectModifier.DeleteById(issue.Id);
                _objectModifier.Apply();

                StatusText.Text = "Удалено некорректных замечаний: " + candidates.Count + ".";
                MessageBox.Show("Удалено некорректных замечаний: " + candidates.Count + ".\r\nПосле очистки рекомендуется перезапустить Pilot-BIM, если старые замечания ранее вызывали ошибки рендера.",
                    "Pilot BCF Exchange — очистка", MessageBoxButton.OK, MessageBoxImage.Information);

                foreach (var issue in candidates)
                {
                    var row = Rows.FirstOrDefault(x => x.Issue.Id == issue.Id);
                    if (row != null)
                        Rows.Remove(row);
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Ошибка очистки: " + ex.Message;
                MessageBox.Show(ex.ToString(), "Pilot BCF Exchange — очистка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false, StatusText.Text);
            }
        }

        private async void OnExport(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            var selected = Rows.Where(x => x.IsSelected).Select(x => x.Issue).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Выберите хотя бы одно замечание.", "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var exportFormat = Format30Radio.IsChecked == true ? BcfXmlVersion.V30 : BcfXmlVersion.V21;
            var dialog = new SaveFileDialog
            {
                Title = "Экспорт замечаний в BCF " + (exportFormat == BcfXmlVersion.V30 ? "3.0" : "2.1"),
                Filter = "BCF XML (*.bcf)|*.bcf|BCF ZIP (*.bcfzip)|*.bcfzip",
                DefaultExt = ".bcf",
                AddExtension = true,
                FileName = MakeSafeFileName(_projectName) + "_замечания.bcf"
            };

            if (dialog.ShowDialog(this) != true)
                return;

            SetBusy(true, "Формирование BCF...");
            try
            {
                // Для каждого замечания создаём отдельный снимок. Pilot временно выделяет
                // связанные элементы, приближает их, делает снимок 960x540, после чего
                // возвращает исходное выделение и положение камеры пользователя.
                StatusText.Text = "Формирование снимков объектов...";
                var snapshotCapture = new FocusedSnapshotCaptureService(_modelViewer);
                var focusedSnapshots = await snapshotCapture.CaptureAsync(selected, 960, 540);

                // Один снимок текущей сцены сохраняем только как резервный вариант для
                // замечаний, у которых не удалось получить отдельный снимок объекта.
                var currentSnapshot = _modelViewer.MakeScreenshot(960, 540);
                var exporter = new BcfExportService(_modelStorage, _modelViewer.ModelVersion);
                var result = exporter.Export(
                    dialog.FileName,
                    _modelViewer.ModelId,
                    _projectName,
                    selected,
                    focusedSnapshots.Snapshots,
                    currentSnapshot,
                    exportFormat);

                foreach (var warning in focusedSnapshots.Warnings)
                    result.Warnings.Add(warning);

                var summary = new StringBuilder();
                summary.AppendLine("BCF " + (exportFormat == BcfXmlVersion.V30 ? "3.0" : "2.1") + " успешно создан:");
                summary.AppendLine(dialog.FileName);
                summary.AppendLine();
                summary.AppendLine("Замечаний: " + result.ExportedTopics);
                summary.AppendLine("Комментариев: " + result.ExportedComments);
                summary.AppendLine("Привязок к объектам: " + result.LinkedComponents);
                summary.AppendLine("Стандартная BCF PerspectiveCamera: " + result.StandardCameraTopics);
                summary.AppendLine("Резервный PilotFocus по объекту: " + result.FocusByObjectTopics);
                summary.AppendLine("Сохранено исходных BCF Selection: " + result.PreservedSourceSelections);
                summary.AppendLine("Замечаний с исключениями видимости: " + result.VisibilityExceptionsTopics);
                summary.AppendLine("Снимков с фокусом на объекте: " + result.FocusedSnapshotTopics);
                if (result.SceneSnapshotFallbackTopics > 0)
                    summary.AppendLine("Снимок текущей сцены 960x540: " + result.SceneSnapshotFallbackTopics);
                if (result.Warnings.Count > 0)
                {
                    summary.AppendLine();
                    summary.AppendLine("Предупреждения:");
                    foreach (var warning in result.Warnings.Distinct().Take(20))
                        summary.AppendLine("• " + warning);
                }

                StatusText.Text = "Экспорт завершён: " + result.ExportedTopics + " замечаний.";
                MessageBox.Show(summary.ToString(), "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Ошибка экспорта: " + ex.Message;
                MessageBox.Show(ex.ToString(), "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false, StatusText.Text);
            }
        }

        // Диагностический журнал импорта: фиксируем только этапы и длительности,
        // без содержимого BIM-модели, BCF-комментариев или IFC-атрибутов.
        private static string BeginImportLog()
        {
            try
            {
                var directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PilotBcfExchange", "Logs");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory,
                    "Import_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".log");
                var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                File.WriteAllText(path, "Pilot BCF Exchange " + version + " — import diagnostics" +
                    Environment.NewLine, Encoding.UTF8);
                return path;
            }
            catch
            {
                return null; // Ошибки журнала не должны блокировать импорт.
            }
        }

        private static void ImportStep(string logPath, Stopwatch watch, string phase)
        {
            if (string.IsNullOrEmpty(logPath))
                return;
            try
            {
                File.AppendAllText(logPath,
                    DateTime.Now.ToString("HH:mm:ss.fff") + " [" +
                    watch.ElapsedMilliseconds + " ms] " + phase + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch
            {
                // Логирование — вспомогательная функция, ошибки игнорируются.
            }
        }

        private async void OnImport(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            var dialog = new OpenFileDialog
            {
                Title = "Импорт BCF в Pilot-BIM",
                Filter = "BCF (*.bcf;*.bcfzip)|*.bcf;*.bcfzip|Все файлы (*.*)|*.*"
            };
            if (dialog.ShowDialog(this) != true)
                return;

            var importLogPath = BeginImportLog();
            var watch = Stopwatch.StartNew();
            ImportStep(importLogPath, watch, "START file=" + Path.GetFileName(dialog.FileName));
            SetBusy(true, "Этап 1/4: чтение BCF...");
            try
            {
                // Чтение ZIP/XML не обращается к SDK Pilot и безопасно выполняется
                // вне UI-потока. Поэтому длительная распаковка не блокирует WPF.
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                var fileName = dialog.FileName;
                ImportStep(importLogPath, watch, "BCF_READ_BEGIN");
                var topics = await Task.Run(() => new BcfImportReader().Read(fileName).ToList());
                ImportStep(importLogPath, watch, "BCF_READ_DONE topics=" + topics.Count +
                    " format=" + (topics.Count > 0 ? topics[0].SourceFormatVersion : "n/a"));
                if (topics.Any(t => t.HasUnsupportedOrthogonalCamera))
                    MessageBox.Show("В BCF обнаружен ортогональный вид. " +
                        "Эта версия сохраняет выбранные IFC-объекты и комментарии, но не переносит ортогональную камеру. " +
                        "Для точного переноса ракурса сохраните исходный BCF.",
                        "Pilot BCF Exchange · камера", MessageBoxButton.OK, MessageBoxImage.Warning);
                if (topics.Any(t => t.SourceViewpointCount > 1))
                {
                    MessageBox.Show("В BCF есть замечания с несколькими Viewpoint. " +
                        "В этой тестовой версии обрабатывается только первый вид каждого замечания. " +
                        "Остальные виды не переносятся. Не используйте экспорт для архивирования таких BCF без исходного файла.",
                        "Pilot BCF Exchange · BCF 3.0", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                if (topics.Count == 0)
                {
                    MessageBox.Show("В выбранном файле не найдено замечаний BCF 2.1/3.0.",
                        "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                // СНАЧАЛА определяем существующие Topic GUID и анализируем изменения.
                // Повторно искать IFC-сцену для уже импортированных замечаний не нужно.
                SetBusy(true, "Этап 2/4: поиск существующих Topic GUID в Pilot...");
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                ImportStep(importLogPath, watch, "DUPLICATES_BEGIN");
                var duplicateDetector = new BcfTopicDuplicateDetector(_objectsRepository, _messagesRepository);
                await duplicateDetector.MarkDuplicatesAsync(_modelViewer.ModelId, topics);
                var duplicates = topics.Count(x => x.DuplicateDetected);
                ImportStep(importLogPath, watch, "DUPLICATES_DONE existing=" + duplicates);

                var newTopics = topics.Where(x => !x.DuplicateDetected).ToList();
                if (newTopics.Count > 0)
                {
                    SetBusy(true, "Этап 3/4: сопоставление новых IFC-объектов...");
                    await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                    ImportStep(importLogPath, watch, "IFC_RESOLVE_BEGIN new=" + newTopics.Count);
                    var resolver = new BcfImportResolver(
                        _objectsRepository, _modelStorage, _modelViewer.ModelVersion);
                    await resolver.ResolveAsync(newTopics);
                    ImportStep(importLogPath, watch, "IFC_RESOLVE_DONE");
                }
                else
                {
                    ImportStep(importLogPath, watch, "IFC_RESOLVE_SKIPPED (no new topics)");
                }
                foreach (var topic in topics.Where(x => x.DuplicateDetected))
                {
                    topic.MatchMessage = "Уже импортировано; повторный поиск IFC не выполнялся";
                    topic.PilotTypeName = "bim_modelIssue";
                    topic.PilotTypeTitle = "Замечание к модели";
                }

                SetBusy(true, "Этап 4/4: открытие окна сравнения...");
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                ImportStep(importLogPath, watch, "IMPORT_WINDOW_BEGIN");
                var importService = new PilotIssueImportService(
                    _objectsRepository,
                    _objectModifier,
                    _messagesRepository,
                    _messageBuilder,
                    _modelViewer,
                    _modelStorage,
                    _modelViewer.ModelVersion);
                var importWindow = new ImportWindow(topics, importService) { Owner = this };
                ImportStep(importLogPath, watch, "IMPORT_WINDOW_SHOW");
                importWindow.ShowDialog();
                ImportStep(importLogPath, watch, "IMPORT_WINDOW_CLOSED");

                // No writes -> the list is still current and a full reload would
                // only generate ~10 seconds of unnecessary server traffic.
                if (importWindow.HasWriteAttempt)
                {
                    SetBusy(false, "Обновление списка замечаний...");
                    ImportStep(importLogPath, watch, "RELOAD_BEGIN");
                    await ReloadAsync();
                    ImportStep(importLogPath, watch, "RELOAD_DONE");
                }
                else
                {
                    ImportStep(importLogPath, watch, "RELOAD_SKIPPED (no write attempted)");
                    StatusText.Text = "BCF проверен. Изменений Pilot не выполнялось.";
                }
            }
            catch (Exception ex)
            {
                ImportStep(importLogPath, watch, "ERROR " + ex);
                StatusText.Text = "Ошибка чтения BCF: " + ex.Message;
                MessageBox.Show(ex.ToString(), "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                ImportStep(importLogPath, watch, "FINISHED");
                SetBusy(false, StatusText.Text);
            }
        }

        private void OnThemeToggleChanged(object sender, RoutedEventArgs e)
        {
            if (DarkThemeToggle != null)
                ThemeHelper.Apply(this, DarkThemeToggle.IsChecked == true, true);
        }

        private void OnClose(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void SetBusy(bool busy, string status)
        {
            _isBusy = busy;
            ExportButton.IsEnabled = !busy;
            ImportButton.IsEnabled = !busy;
            DeleteButton.IsEnabled = !busy;
            IssuesGrid.IsEnabled = !busy;
            StatusText.Text = status;
            Cursor = busy ? System.Windows.Input.Cursors.Wait : null;
        }

        private static string MakeSafeFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "Pilot_BIM";

            foreach (var invalid in Path.GetInvalidFileNameChars())
                value = value.Replace(invalid, '_');
            return value.Trim();
        }
    }
}
