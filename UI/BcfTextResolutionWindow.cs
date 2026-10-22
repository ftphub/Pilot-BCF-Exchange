using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PilotBcfExchange.Models;
using PilotBcfExchange.Services;

namespace PilotBcfExchange.UI
{
    /// <summary>One Topic at a time. No edit is executed until the user confirms.</summary>
    internal sealed class BcfTextResolutionWindow : Window
    {
        private readonly RadioButton[] _titleChoice;
        private readonly RadioButton[] _descriptionChoice;
        private readonly Button _apply;

        internal TextResolutionChoice TitleChoice { get { return Choice(_titleChoice); } }
        internal TextResolutionChoice DescriptionChoice { get { return Choice(_descriptionChoice); } }

        internal BcfTextResolutionWindow(BcfImportTopic topic)
        {
            Title = "Pilot BCF Exchange — разрешение текстовых конфликтов";
            Width = 1040; Height = 740; MinWidth = 760; MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            ThemeHelper.Apply(this, ThemeHelper.IsDark(), false);
            var root = new DockPanel { Margin = new Thickness(18) };
            Content = root;
            var footer = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            _apply = new Button { Content = "Применить решения", IsEnabled = false,
                MinWidth = 170, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 0),
                ToolTip = "Применяет только явно выбранные поля. Изменённые за это время данные Pilot блокируют операцию." };
            _apply.Click += (s, e) => { DialogResult = true; };
            footer.Children.Add(_apply);
            var cancel = new Button { Content = "Отмена", MinWidth = 100, IsCancel = true,
                Padding = new Thickness(12, 7, 12, 7), ToolTip = "Закрывает окно без записи данных." };
            cancel.Click += (s, e) => { DialogResult = false; };
            footer.Children.Add(cancel);
            DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            root.Children.Add(scroll);
            var body = new StackPanel(); scroll.Content = body;
            body.Children.Add(Label("Разрешение изменений названия и описания", 22, true));
            body.Children.Add(Label("BCF Topic GUID: " + topic.TopicGuid.ToString("D"), 12));
            var note = Label("Сравниваются три значения: предыдущий импорт BCF, текущее значение Pilot и новый BCF. " +
                "По умолчанию всё пропускается. «Оставить Pilot» сохраняет локальный текст, но подтверждает " +
                "получение новой версии BCF; «Принять BCF» записывает новый текст. «Пропустить» ничего не меняет. " +
                "Комментариев, статусов, камеры, IFC-привязки и видов операция не касается.", 13);
            note.Margin = new Thickness(0, 10, 0, 15);
            note.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(note);

            _titleChoice = AddField(body, "Название", topic.PendingTitleChange,
                topic.ComparisonSourceTitle, topic.ComparisonPilotTitle, topic.Title);
            _descriptionChoice = AddField(body, "Описание", topic.PendingDescriptionChange,
                topic.ComparisonSourceDescription, topic.ComparisonPilotDescription, topic.Description);
            // Show decisions without a popup. ComboBox options were invisible during a
            // Pilot-BIM 26.11 test (possibly due to host styles); avoid that risk
            // for operations which can modify user data.
            foreach (var button in _titleChoice) button.Checked += (s, e) => UpdateButton();
            foreach (var button in _descriptionChoice) button.Checked += (s, e) => UpdateButton();
            UpdateButton();
        }

        private void UpdateButton()
        {
            _apply.IsEnabled = TitleChoice != TextResolutionChoice.Skip ||
                DescriptionChoice != TextResolutionChoice.Skip;
        }

        private static RadioButton[] AddField(Panel parent, string heading, bool changed,
            string previous, string pilot, string incoming)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 17) };
            parent.Children.Add(panel);
            var situation = !changed ? "без изменений BCF" : previous == null ? "нет истории" :
                !BcfTextConflictResolution.Same(pilot, previous) &&
                !BcfTextConflictResolution.Same(pilot, incoming) ? "КОНФЛИКТ — изменено в обеих системах" :
                BcfTextConflictResolution.Same(pilot, incoming) ? "одинаковые значения Pilot и BCF" :
                "изменение только в BCF";
            panel.Children.Add(Label(heading + " — " + situation, 17, true));
            var grid = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            for (int i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            AddValue(grid, 0, "Предыдущий BCF", previous);
            AddValue(grid, 1, "Текущий Pilot", pilot);
            AddValue(grid, 2, "Новый BCF", incoming);
            panel.Children.Add(grid);
            // Explicit controls and foreground colors avoid host-specific ComboBox
            // popup styles. A separate GroupName keeps the choices for Title and
            // Description independent.
            var row = new WrapPanel { Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 3, 0, 0) };
            var prompt = Label("Решение: ", 13, true);
            prompt.VerticalAlignment = VerticalAlignment.Center;
            prompt.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(prompt);

            var labels = new[] { "Пропустить", "Оставить Pilot", "Принять BCF" };
            var help = new[]
            {
                "Не менять это поле и не обновлять историю его синхронизации.",
                "Оставить текст Pilot, но отметить новую версию BCF как рассмотренную.",
                "Заменить текст Pilot значением из нового BCF и обновить историю поля."
            };
            var choices = new RadioButton[3];
            var groupName = "PilotBcfTextDecision_" + Guid.NewGuid().ToString("N");
            var canChoose = changed && previous != null;

            // Prevent implicit styling inherited from the Pilot host window.
            var radioStyle = new Style(typeof(RadioButton));
            radioStyle.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
            radioStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));

            for (int i = 0; i < choices.Length; i++)
            {
                var content = Label(labels[i], 13);
                if (!canChoose)
                    content.SetResourceReference(TextBlock.ForegroundProperty, "UiDisabledTextBrush");
                var choice = new RadioButton
                {
                    Content = content,
                    GroupName = groupName,
                    Style = radioStyle,
                    IsEnabled = canChoose,
                    IsChecked = i == 0,
                    Margin = new Thickness(0, 0, 24, 0),
                    Padding = new Thickness(4, 5, 4, 5),
                    VerticalAlignment = VerticalAlignment.Center,
                    MinHeight = 26,
                    ToolTip = help[i]
                };
                choice.SetResourceReference(Control.ForegroundProperty,
                    canChoose ? "UiTextBrush" : "UiDisabledTextBrush");
                ToolTipService.SetShowOnDisabled(choice, true);
                choices[i] = choice;
                row.Children.Add(choice);
            }
            panel.Children.Add(row);
            if (!changed) panel.Children.Add(Label("Поле не менялось во входящем BCF. Выбор недоступен.", 12));
            if (changed && previous == null)
                panel.Children.Add(Label("Нет исходного значения BCF. Для безопасности обновление запрещено.", 12));
            return choices;
        }

        private static void AddValue(Grid grid, int column, string heading, string value)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            panel.Children.Add(Label(heading, 12, true));
            var box = new TextBox { Text = value ?? "(нет истории)", IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap, Height = 105, Padding = new Thickness(9),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(1) };
            box.SetResourceReference(Control.BackgroundProperty, "UiInputBackground");
            box.SetResourceReference(Control.ForegroundProperty, "UiTextBrush");
            box.SetResourceReference(Control.BorderBrushProperty, "UiBorderBrush");
            panel.Children.Add(box);
            Grid.SetColumn(panel, column);
            grid.Children.Add(panel);
        }

        private static TextBlock Label(string text, int size, bool bold = false)
        {
            var block = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            block.SetResourceReference(TextBlock.ForegroundProperty, "UiTextBrush");
            return block;
        }

        private static TextResolutionChoice Choice(RadioButton[] buttons)
        {
            if (buttons == null || buttons.Length != 3 || !buttons[0].IsEnabled)
                return TextResolutionChoice.Skip;
            if (buttons[1].IsChecked == true) return TextResolutionChoice.KeepPilot;
            if (buttons[2].IsChecked == true) return TextResolutionChoice.AcceptBcf;
            return TextResolutionChoice.Skip;
        }
    }
}
