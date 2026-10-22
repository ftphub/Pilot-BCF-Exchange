using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PilotBcfExchange.Models;

namespace PilotBcfExchange.UI
{
    // Detailed read-only comparison; no object, camera or comment is modified here.
    public sealed class BcfCompareWindow : Window
    {

        internal BcfCompareWindow(BcfImportTopic topic)
        {
            Title = "Pilot BCF Exchange — сравнение (без записи)";
            Width = 920; Height = 680; MinWidth = 730; MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            ThemeHelper.Apply(this, ThemeHelper.IsDark(), false);
            var root = new DockPanel { Margin = new Thickness(20) };
            Content = root;

            var footer = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var close = new Button { Content = "Закрыть", MinWidth = 110, Padding = new Thickness(14, 7, 14, 7),
                ToolTip = "Закрывает окно сравнения без изменения замечания, комментариев и модели Pilot." };
            close.Click += (s, e) => Close();
            footer.Children.Add(close);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            root.Children.Add(scroll);
            var content = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            scroll.Content = content;
            content.Children.Add(Text("Сравнение замечания BCF", 24, "UiTextBrush", true));
            content.Children.Add(Text("Только просмотр. Изменения Pilot здесь не применяются.", 13, "UiMutedTextBrush"));
            var header = Text("Состояние: " + Status(topic.ChangeState) + "   •   Topic GUID: " + topic.TopicGuid.ToString("D"), 13, "UiAccentBrush", true);
            header.Margin = new Thickness(0, 14, 0, 12);
            content.Children.Add(header);

            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            var old = Group("Pilot / последняя сохранённая база BCF", new[] {
                Pair("Название в Pilot", topic.ComparisonPilotTitle ?? topic.ExistingPilotIssueTitle ?? "Не найдено"),
                Pair("Название в предыдущем BCF", topic.ComparisonSourceTitle ?? "История недоступна"),
                Pair("Описание в Pilot", topic.ComparisonPilotDescription ?? "Не получено"),
                Pair("Описание в предыдущем BCF", topic.ComparisonSourceDescription ?? "История недоступна"),
                Pair("Исходный BCF", topic.ChangeState == BcfImportChangeState.Unknown
                    ? "Контрольная версия не сохранена" : "Есть сохранённые контрольные отпечатки"),
                Pair("Важное ограничение", "Для комментариев/камеры сохранены хэши, а не тексты. " +
                     "Старую картинку и подробный текст восстановить здесь невозможно.")
            });
            Grid.SetColumn(old, 0);
            cols.Children.Add(old);
            var fresh = Group("Новый BCF, выбранный пользователем", new[] {
                Pair("Название", topic.Title),
                Pair("Статус BCF", topic.TopicStatus),
                Pair("Описание", topic.Description),
                Pair("Комментариев в файле", topic.Comments.Count.ToString()),
                Pair("IFC объектов в Selection", topic.IfcGuids.Count.ToString()),
                Pair("Основной снимок", topic.Snapshot != null && topic.Snapshot.Length > 0 ? "Есть" : "Нет")
            });
            Grid.SetColumn(fresh, 1);
            cols.Children.Add(fresh);
            content.Children.Add(cols);

            var section = Text("Обнаруженные отличия", 19, "UiTextBrush", true);
            section.Margin = new Thickness(0, 22, 0, 8);
            content.Children.Add(section);
            var details = new TextBox {
                Text = topic.ChangeDetails ?? "Данные для сравнения отсутствуют.",
                IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14), MinHeight = 105, MaxHeight = 260,
                FontSize = 13
            };
            details.SetResourceReference(Control.BackgroundProperty, "UiInputBackground");
            details.SetResourceReference(Control.ForegroundProperty, "UiTextBrush");
            details.SetResourceReference(Control.BorderBrushProperty, "UiBorderBrush");
            content.Children.Add(details);
            var note = Text("Безопасность: комментарии с GUID можно синхронизировать отдельно. " +
                "Название и описание можно обновить отдельно, если нет конфликта. " +
                "Статус, камера, Viewpoint и видимость не синхронизируются.", 12, "UiMutedTextBrush");
            note.Margin = new Thickness(0, 12, 0, 5);
            note.TextWrapping = TextWrapping.Wrap;
            content.Children.Add(note);
        }
        private static string Status(BcfImportChangeState state)
        {
            switch (state)
            {
                case BcfImportChangeState.New: return "Новое";
                case BcfImportChangeState.Changed: return "Есть изменения";
                case BcfImportChangeState.Unchanged: return "Без изменений";
                case BcfImportChangeState.Conflict: return "Конфликт";
                default: return "Требует сверки";
            }
        }
        private static Border Group(string heading, IEnumerable<KeyValuePair<string, string>> fields)
        {
            var sp = new StackPanel();
            sp.Children.Add(Text(heading, 15, "UiTextBrush", true));
            foreach (var item in fields)
            {
                var label = Text(item.Key, 11, "UiMutedTextBrush");
                label.Margin = new Thickness(0, 11, 0, 1);
                sp.Children.Add(label);
                var value = Text(string.IsNullOrWhiteSpace(item.Value) ? "—" : item.Value, 13, "UiTextBrush");
                value.TextWrapping = TextWrapping.Wrap;
                sp.Children.Add(value);
            }
            var card = new Border { Margin = new Thickness(0, 0, 12, 0), CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1), MinHeight = 225,
                Padding = new Thickness(15), Child = sp };
            card.SetResourceReference(Border.BackgroundProperty, "UiPanelBackground");
            card.SetResourceReference(Border.BorderBrushProperty, "UiBorderBrush");
            return card;
        }
        private static KeyValuePair<string, string> Pair(string key, string value)
        {
            return new KeyValuePair<string, string>(key, value);
        }
        private static TextBlock Text(string value, int size, string brushKey, bool bold = false)
        {
            var block = new TextBlock { Text = value, FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            return block;
        }
    }
}
