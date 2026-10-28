using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Data;
using PilotBcfExchange.Models;
using PilotBcfExchange.Services;

namespace PilotBcfExchange.UI
{
    public partial class ImportWindow : Window
    {
        private readonly PilotIssueImportService _importService;
        private bool _isBusy;
        public bool HasWriteAttempt { get; private set; }
        private bool _showDetails;

        internal ImportWindow(IEnumerable<BcfImportTopic> topics, PilotIssueImportService importService)
        {
            InitializeComponent();
            // Используем версию фактически загруженной DLL, а не текстовый номер окна.
            var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            var versionText = version == null ? "не определена" : version.ToString();
            VersionText.Text = "Версия плагина: " + versionText + "  •  BCF XML 2.1 / 3.0";
            Title = "Pilot BCF Exchange " + versionText + " — импорт";
            DarkThemeToggle.IsChecked = ThemeHelper.IsDark();
            ThemeHelper.Apply(this, DarkThemeToggle.IsChecked == true, false);

            _importService = importService;
            Rows = new ObservableCollection<BcfImportRow>(topics.Select(x => new BcfImportRow(x)));
            foreach (var row in Rows)
                row.PropertyChanged += OnSelectionChanged;
            DataContext = this;
            UpdateSelectionSummary();

            var matched = Rows.Count(x => x.Topic.ObjectMatched);
            var duplicates = Rows.Count(x => x.Topic.DuplicateDetected);
            StatusText.Text = "BCF: " + Rows.Count + ", IFC найдено: " + matched +
                ", новых: " + (Rows.Count - duplicates) +
                ", изменённых: " + Rows.Count(x => x.Topic.ChangeState == BcfImportChangeState.Changed) +
                ", конфликтов: " + Rows.Count(x => x.Topic.ChangeState == BcfImportChangeState.Conflict) +
                ", без изменений: " + Rows.Count(x => x.Topic.ChangeState == BcfImportChangeState.Unchanged) +
                ", требуется сверка: " + Rows.Count(x => x.Topic.ChangeState == BcfImportChangeState.Unknown) + "." +
                (Rows.Any(x => !x.Topic.DuplicateDetected && !x.Topic.ObjectMatched)
                    ? " BCF без IFC-привязки доступны только для просмотра; создание запрещено."
                    : string.Empty);
        }

        public ObservableCollection<BcfImportRow> Rows { get; private set; }


        private void OnFilterChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (Rows == null) return;
            var text = (FilterTextBox.Text ?? string.Empty).Trim();
            var view = CollectionViewSource.GetDefaultView(Rows);
            if (view == null) return;
            view.Filter = item =>
            {
                var row = item as BcfImportRow;
                return row != null && (text.Length == 0 ||
                    ContainsText(row.Title, text) || ContainsText(row.ChangeStateText, text) ||
                    ContainsText(row.ChangeSummary, text) || ContainsText(row.Match, text) ||
                    ContainsText(row.IfcGuid, text) || ContainsText(row.AssignedTo, text));
            };
            view.Refresh();
            UpdateSelectionSummary();
        }

        private static bool ContainsText(string value, string fragment)
        {
            return !string.IsNullOrEmpty(value) &&
                value.IndexOf(fragment, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private IEnumerable<BcfImportRow> VisibleRows()
        {
            return TopicsGrid.Items.Cast<object>().OfType<BcfImportRow>();
        }

        private void OnToggleDetails(object sender, RoutedEventArgs e)
        {
            _showDetails = !_showDetails;
            foreach (var index in new[] { 6, 7, 8, 9, 10, 12 })
                TopicsGrid.Columns[index].Visibility = _showDetails ? Visibility.Visible : Visibility.Collapsed;
            DetailsButton.Content = _showDetails ? "Основные столбцы" : "Все столбцы";
            DetailsButton.ToolTip = _showDetails
                ? "Скрывает дополнительные столбцы и оставляет основной набор данных."
                : "Показывает дополнительные сведения: тип BCF, статус, ответственного, тип Pilot.";
        }

        private void OnSelectionChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "IsSelected" || e.PropertyName == "IsUpdateSelected" || e.PropertyName == "IsTextSelected")
                UpdateSelectionSummary();
        }

        private void UpdateSelectionSummary()
        {
            SelectedCountText.Text = "На создание: " + Rows.Count(x => x.IsSelected) +
                ", комментарии: " + Rows.Count(x => x.IsUpdateSelected) +
                ", текст: " + Rows.Count(x => x.IsTextSelected) + " из " + Rows.Count +
                " · показано: " + VisibleRows().Count();
        }

        private void OnSelectMatched(object sender, RoutedEventArgs e)
        {
            foreach (var row in VisibleRows())
                row.IsSelected = row.Topic.ObjectMatched && !row.Topic.DuplicateDetected;
        }

        private void OnSelectUpdates(object sender, RoutedEventArgs e)
        {
            foreach (var row in VisibleRows())
                row.IsUpdateSelected = row.CanUpdateComments;
        }

        private void OnSelectTextUpdates(object sender, RoutedEventArgs e)
        {
            foreach (var row in VisibleRows()) row.IsTextSelected = row.CanUpdateText;
        }

        private void OnCompareSelected(object sender, RoutedEventArgs e)
        {
            var row = TopicsGrid.SelectedItem as BcfImportRow ?? Rows.FirstOrDefault(x => x.IsUpdateSelected);
            if (row == null)
            {
                MessageBox.Show("Выделите строку замечания в таблице (не только галочку).",
                    "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            new BcfCompareWindow(row.Topic) { Owner = this }.ShowDialog();
        }

        private void OnClearSelection(object sender, RoutedEventArgs e)
        {
            foreach (var row in Rows)
            {
                row.IsSelected = false;
                row.IsUpdateSelected = false;
                row.IsTextSelected = false;
            }
        }

        private async void OnImport(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            var selected = Rows.Where(x => x.IsSelected).Select(x => x.Topic).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(
                    "Нет замечаний, доступных для безопасного создания.\n\n" +
                    "BCF без подтверждённой IFC-привязки можно просмотреть и сравнить, " +
                    "но создавать в BIM-модели нельзя: Pilot-BIM 26.19 может аварийно завершить " +
                    "обновление таких замечаний.",
                    "Pilot BCF Exchange — безопасный импорт",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (selected.Any(x => !x.ObjectMatched || x.PilotElementId == Guid.Empty ||
                                  x.RemarksFolderId == Guid.Empty || x.DuplicateDetected))
            {
                MessageBox.Show(
                    "Импорт отменён: в выбранных строках есть замечания без подтверждённой " +
                    "BIM-привязки или уже импортированные Topic. Данные Pilot не изменены.",
                    "Pilot BCF Exchange — защита базы",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetBusy(true, "Создание замечаний Pilot...");
            try
            {
                HasWriteAttempt = true;
                var result = await _importService.ImportAsync(selected);
                var summary = new StringBuilder();
                summary.AppendLine("Импорт BCF завершён.");
                summary.AppendLine();
                summary.AppendLine("Создано замечаний: " + result.ImportedTopics);
                summary.AppendLine("С привязкой к BIM-объекту: " + result.LinkedTopics);
                summary.AppendLine("Сообщений в обсуждении Pilot (включая служебные): " + result.ImportedComments);
                if (result.DuplicateTopics > 0)
                    summary.AppendLine("Пропущено дублей по BCF Topic GUID: " + result.DuplicateTopics);
                if (result.SkippedTopics > 0)
                    summary.AppendLine("Пропущено: " + result.SkippedTopics);
                if (result.FailedTopics > 0)
                    summary.AppendLine("Ошибок: " + result.FailedTopics);
                if (result.Warnings.Count > 0)
                {
                    summary.AppendLine();
                    summary.AppendLine("Предупреждения:");
                    foreach (var warning in result.Warnings.Distinct().Take(20))
                        summary.AppendLine("• " + warning);
                }

                StatusText.Text = "Создано: " + result.ImportedTopics +
                    ", пропущено: " + result.SkippedTopics +
                    ", ошибок: " + result.FailedTopics + ".";
                MessageBox.Show(summary.ToString(), "Pilot BCF Exchange", MessageBoxButton.OK,
                    result.FailedTopics == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Ошибка импорта: " + ex.Message;
                MessageBox.Show(ex.ToString(), "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false, StatusText.Text);
            }
        }

        private async void OnUpdateComments(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            var selected = Rows.Where(x => x.IsUpdateSelected && x.CanUpdateComments)
                .Select(x => x.Topic).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Нет новых комментариев для добавления или подтверждения. " +
                    "Выбор в столбце «Комментарии +» доступен для изменившихся BCF " +
                    "при наличии безопасной истории GUID. Старые импорты без истории требуют ручной сверки.",
                    "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show("Синхронизировать BCF-комментарии в " + selected.Count +
                " существующих замечаниях Pilot?\n" +
                "Потенциально новых: " + selected.Sum(x => x.PendingBcfComments) + ".\n\n" +
                "Внимание: операция добавляет только ещё не переданные сообщения с GUID " +
                "и подтверждает контрольный отпечаток Comments. " +
                "Не меняет статус, название, камеру, виды или снимок. " +
                "Работайте только в тестовой базе. Продолжить?",
                "Pilot BCF Exchange — подтверждение", MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            SetBusy(true, "Добавление новых BCF-комментариев...");
            try
            {
                HasWriteAttempt = true;
                var result = await _importService.AppendNewCommentsAsync(selected);
                var message = "Добавлено комментариев: " + result.AddedComments +
                    "\nЗатронуто замечаний: " + result.UpdatedTopics +
                    "\nПропущено: " + result.SkippedTopics +
                    "\nОшибок: " + result.FailedTopics +
                    "\nОбновлён контрольный отпечаток комментариев: " + result.BaselinesUpdated +
                    "\n\nСтатус, название, камера и BIM-привязка не менялись. " +
                    "Закройте окно и импортируйте BCF повторно для обновления результата сравнения.";
                if (result.Warnings.Count > 0)
                    message += "\n\nПредупреждения:\n" + string.Join("\n", result.Warnings.Take(12));
                MessageBox.Show(message, "Pilot BCF Exchange", MessageBoxButton.OK,
                    result.FailedTopics == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
                StatusText.Text = "Добавлено комментариев: " + result.AddedComments + ".";
                foreach (var row in Rows) row.IsUpdateSelected = false;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Ошибка синхронизации: " + ex.Message;
                MessageBox.Show(ex.ToString(), "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { SetBusy(false, StatusText.Text); }
        }

        private static string ClipText(string value)
        {
            var text = (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ");
            return text.Length <= 140 ? text : text.Substring(0, 140) + "…";
        }

        private async void OnUpdateText(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            var selected = Rows.Where(x => x.IsTextSelected && x.CanUpdateText).Select(x => x.Topic).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Нет подтверждённых бесконфликтных изменений названия или описания. " +
                    "Старые замечания без истории и конфликтующие изменения доступны только для просмотра.",
                    "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var preview = string.Join("\n", selected.Take(10).Select(x =>
                "• " + x.Title +
                (x.PendingTitleChange ? "\n  Название Pilot: " + ClipText(x.ComparisonPilotTitle) +
                    "\n  Название BCF: " + ClipText(x.Title) : "") +
                (x.PendingDescriptionChange ? "\n  Описание Pilot: " + ClipText(x.ComparisonPilotDescription) +
                    "\n  Описание BCF: " + ClipText(x.Description) : "")));
            if (MessageBox.Show("Обновить название/описание у " + selected.Count +
                " существующих замечаний?\n\n" + preview +
                "\n\nКонфликты и замечания без базы сравнения будут пропущены. " +
                "Комментарии, статусы, камеры, снимки и IFC-привязки не меняются. " +
                "Выполняйте в тестовой базе. Продолжить?",
                "Pilot BCF Exchange — текстовые изменения", MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            SetBusy(true, "Обновление названий и описаний...");
            try
            {
                HasWriteAttempt = true;
                var result = await _importService.UpdateTextAsync(selected);
                var message = "Обновлено замечаний: " + result.UpdatedTopics +
                    "\nПодтверждено изменений названия: " + result.TitleBaselinesUpdated +
                    "\nПодтверждено изменений описания: " + result.DescriptionBaselinesUpdated +
                    "\nПропущено: " + result.SkippedTopics + "\nОшибок: " + result.FailedTopics +
                    "\n\nПовторно откройте BCF для обновления состояния сравнения.";
                if (result.Warnings.Count > 0)
                    message += "\n\nПредупреждения:\n" + string.Join("\n", result.Warnings.Take(12));
                MessageBox.Show(message, "Pilot BCF Exchange", MessageBoxButton.OK,
                    result.FailedTopics == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
                foreach (var row in Rows) row.IsTextSelected = false;
                StatusText.Text = "Обновлено текстовых замечаний: " + result.UpdatedTopics + ".";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Ошибка текстовой синхронизации: " + ex.Message;
                MessageBox.Show(ex.ToString(), "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { SetBusy(false, StatusText.Text); }
        }

        private async void OnResolveTextConflict(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            var row = TopicsGrid.SelectedItem as BcfImportRow;
            if (row == null)
            {
                MessageBox.Show("Выделите строку существующего замечания с текстовыми изменениями. " +
                    "Для сравнения галочку ставить не требуется.", "Pilot BCF Exchange",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var topic = row.Topic;
            if (!topic.DuplicateDetected || topic.ChangeState == BcfImportChangeState.Unknown ||
                (!topic.PendingTitleChange && !topic.PendingDescriptionChange))
            {
                MessageBox.Show("Для выбранного замечания нет изменений названия или описания " +
                    "с полноценной исходной историей BCF. Старые записи без истории не обновляются.",
                    "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dialog = new BcfTextResolutionWindow(topic) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            var request = new BcfTextResolutionRequest
            {
                Topic = topic,
                TitleChoice = dialog.TitleChoice,
                DescriptionChoice = dialog.DescriptionChoice,
                ExpectedPilotTitle = topic.ComparisonPilotTitle,
                ExpectedPilotDescription = topic.ComparisonPilotDescription,
                ExpectedSourceTitle = topic.ComparisonSourceTitle,
                ExpectedSourceDescription = topic.ComparisonSourceDescription
            };
            if (request.TitleChoice == TextResolutionChoice.Skip &&
                request.DescriptionChoice == TextResolutionChoice.Skip) return;
            var explanation = "Название: " + ResolutionLabel(request.TitleChoice) +
                "\nОписание: " + ResolutionLabel(request.DescriptionChoice) +
                "\n\nПропуск: никаких изменений. Оставить Pilot: исходное поле Pilot сохранится, " +
                "но новая BCF-версия этого поля будет подтверждена в истории. " +
                "Принять BCF: поле Pilot будет изменено на новое значение BCF.\n\n" +
                "Комментарии, статус, вид, камера и BIM-привязка не изменяются. " +
                "Работайте только в тестовой базе. Применить?";
            if (MessageBox.Show(explanation, "Pilot BCF Exchange — подтвердите решения",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            SetBusy(true, "Проверка актуальности и разрешение текстовых конфликтов...");
            try
            {
                HasWriteAttempt = true;
                var result = await _importService.ResolveTextAsync(request);
                MessageBox.Show("Обновлено замечаний: " + result.UpdatedTopics +
                    "\nНазвание: принято BCF — " + result.TitleAccepted + ", оставлено Pilot — " + result.TitleKept +
                    "\nОписание: принято BCF — " + result.DescriptionAccepted + ", оставлено Pilot — " + result.DescriptionKept +
                    "\n\nЗакройте окно и импортируйте BCF повторно для нового сравнения.",
                    "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Information);
                row.IsTextSelected = false;
                StatusText.Text = "Текстовое решение применено. Повторно откройте BCF для обновления таблицы.";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Разрешение конфликта отклонено: " + ex.Message;
                MessageBox.Show("Изменения не подтверждены: " + ex.Message +
                    "\nПовторно откройте BCF и проверьте поля перед следующей попыткой.",
                    "Pilot BCF Exchange", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { SetBusy(false, StatusText.Text); }
        }

        private static string ResolutionLabel(TextResolutionChoice choice)
        {
            return choice == TextResolutionChoice.AcceptBcf ? "Принять BCF" :
                choice == TextResolutionChoice.KeepPilot ? "Оставить Pilot" : "Пропустить";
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

        private void SetBusy(bool busy, string text)
        {
            _isBusy = busy;
            ImportButton.IsEnabled = !busy;
            UpdateCommentsButton.IsEnabled = !busy;
            UpdateTextButton.IsEnabled = !busy;
            ResolveTextButton.IsEnabled = !busy;
            TopicsGrid.IsEnabled = !busy;
            StatusText.Text = text;
            Cursor = busy ? System.Windows.Input.Cursors.Wait : null;
        }
    }
}
