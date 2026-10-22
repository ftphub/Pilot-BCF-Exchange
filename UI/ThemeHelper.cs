using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PilotBcfExchange.UI
{
    /// <summary>
    /// Единственная палитра всех окон BCF Exchange. В частности, окна сравнения,
    /// открытые после смены темы, больше не используют жёсткую светлую раскраску.
    /// Не меняет ресурсы и системную тему приложения Pilot-BIM.
    /// </summary>
    internal static class ThemeHelper
    {
        private static bool? _manualPreference;
        private static bool _applying;

        public static bool IsDark()
        {
            if (_manualPreference.HasValue) return _manualPreference.Value;
            var app = Application.Current;
            if (app != null && app.MainWindow != null)
            {
                var brush = app.MainWindow.Background as SolidColorBrush;
                if (brush != null) return Brightness(brush.Color) < 135;
            }
            return Brightness(SystemColors.WindowColor) < 135;
        }

        public static void Apply(Window window, bool dark, bool rememberChoice)
        {
            if (window == null || _applying) return;
            if (rememberChoice) _manualPreference = dark;
            _applying = true;
            try
            {
                ApplyWindow(window, dark);
                if (rememberChoice && Application.Current != null)
                {
                    // Новая выбранная пользователем тема применяется ко всем
                    // открытым окнам НАШЕГО расширения, но не к окнам Pilot.
                    foreach (Window item in Application.Current.Windows)
                        if (!ReferenceEquals(item, window) && item.GetType().Namespace == typeof(ThemeHelper).Namespace)
                            ApplyWindow(item, dark);
                }
            }
            finally { _applying = false; }
        }

        private static void ApplyWindow(Window window, bool dark)
        {
            var palette = dark ? DarkPalette : LightPalette;
            foreach (var color in palette)
                Set(window, color.Key, color.Value);
            if (window is BcfCompareWindow || window is BcfTextResolutionWindow)
                InstallDialogStyles(window);
            window.SetResourceReference(Control.BackgroundProperty, "UiWindowBackground");
            window.SetResourceReference(Control.ForegroundProperty, "UiTextBrush");
            var toggle = window.FindName("DarkThemeToggle") as CheckBox;
            if (toggle != null && toggle.IsChecked != dark) toggle.IsChecked = dark;
        }

        private static readonly IDictionary<string, string> LightPalette = new Dictionary<string, string>
        {
            { "UiWindowBackground", "#F8F9FB" }, { "UiPanelBackground", "#FFFFFF" },
            { "UiAlternateRowBackground", "#F4F5F8" }, { "UiTextBrush", "#20242C" },
            { "UiMutedTextBrush", "#626B79" }, { "UiBorderBrush", "#DDE1E8" },
            { "UiButtonBrush", "#ECEFF4" }, { "UiSelectionBrush", "#E7DDF5" },
            { "UiAccentBrush", "#7354A4" }, { "UiAccentTextBrush", "#FFFFFF" },
            { "UiDangerBrush", "#AD3543" }, { "UiInputBackground", "#FFFFFF" },
            { "UiDisabledTextBrush", "#828997" }, { "UiTooltipBackground", "#FFFFFF" },
            { "UiRowHoverBrush", "#EDE8F5" }
        };
        private static readonly IDictionary<string, string> DarkPalette = new Dictionary<string, string>
        {
            { "UiWindowBackground", "#1C1D21" }, { "UiPanelBackground", "#292B31" },
            { "UiAlternateRowBackground", "#30333A" }, { "UiTextBrush", "#F3F4F7" },
            { "UiMutedTextBrush", "#BAC0CA" }, { "UiBorderBrush", "#494E59" },
            { "UiButtonBrush", "#393D46" }, { "UiSelectionBrush", "#4B3B69" },
            { "UiAccentBrush", "#AA89DC" }, { "UiAccentTextBrush", "#16121E" },
            { "UiDangerBrush", "#FF9DA9" }, { "UiInputBackground", "#32353D" },
            { "UiDisabledTextBrush", "#ADB1BA" }, { "UiTooltipBackground", "#343840" },
            { "UiRowHoverBrush", "#383342" }
        };

        /// <summary>
        /// Programmatically constructed dialog windows do not have XAML styles;
        /// give them window-scoped styles so Pilot host resources cannot force
        /// pale text on a pale panel (or the reverse).
        /// </summary>
        private static void InstallDialogStyles(Window window)
        {
            if (window.Resources.Contains(typeof(Button))) return;

            var button = new Style(typeof(Button));
            button.Setters.Add(new Setter(Control.BackgroundProperty,
                window.Resources["UiButtonBrush"]));
            button.Setters.Add(new Setter(Control.ForegroundProperty,
                window.Resources["UiTextBrush"]));
            button.Setters.Add(new Setter(Control.BorderBrushProperty,
                window.Resources["UiBorderBrush"]));
            button.Setters.Add(new Setter(Control.MinHeightProperty, 34.0));
            button.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 7, 12, 7)));
            button.Setters.Add(new Setter(System.Windows.Controls.ToolTipService.ShowOnDisabledProperty, true));
            window.Resources[typeof(Button)] = button;

            var textbox = new Style(typeof(TextBox));
            textbox.Setters.Add(new Setter(Control.BackgroundProperty,
                window.Resources["UiInputBackground"]));
            textbox.Setters.Add(new Setter(Control.ForegroundProperty,
                window.Resources["UiTextBrush"]));
            textbox.Setters.Add(new Setter(Control.BorderBrushProperty,
                window.Resources["UiBorderBrush"]));
            window.Resources[typeof(TextBox)] = textbox;

            var radio = new Style(typeof(RadioButton));
            radio.Setters.Add(new Setter(Control.ForegroundProperty,
                window.Resources["UiTextBrush"]));
            window.Resources[typeof(RadioButton)] = radio;
        }

        private static void Set(Window window, string key, string hex)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var existing = window.Resources[key] as SolidColorBrush;
            // Меняем цвет существующей кисти. Это также обновляет уже созданные
            // контроли WPF, удерживающие ссылку на неё через шаблон или стиль.
            if (existing != null && !existing.IsFrozen) existing.Color = color;
            else window.Resources[key] = new SolidColorBrush(color);
        }
        private static double Brightness(Color color)
        {
            return .2126 * color.R + .7152 * color.G + .0722 * color.B;
        }
    }
}
