using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Veil;

internal sealed class SettingsWindow : Window
{
    public SettingsWindow(Ui ui, Preferences preferences, Func<Shortcut, Corner, string?> save)
    {
        Title = "Veil Settings";
        Width = 328;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        Topmost = true;
        Background = ui.Surface;
        Foreground = ui.Text;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;

        var shortcut = preferences.Shortcut;
        var corner = preferences.Corner;
        var layout = new StackPanel { Margin = new Thickness(19, 16, 19, 17) };
        Content = new Border
        {
            BorderBrush = ui.Outline, BorderThickness = new Thickness(1), Background = ui.Surface, Child = layout
        };

        var header = new TextBlock { Text = "Veil settings", FontSize = 17, FontWeight = FontWeights.SemiBold };
        header.MouseLeftButtonDown += (_, _) => DragMove();
        layout.Children.Add(header);
        const string label = "Drawing shortcut";
        layout.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 16, 0, 6) });
        var capture = new TextBox
        {
            Text = shortcut.ToString(), IsReadOnly = true, Padding = new Thickness(8, 5, 8, 5),
            Foreground = ui.Text, Background = ui.Hover, BorderBrush = ui.Outline,
            BorderThickness = new Thickness(1), Cursor = Cursors.Hand
        };
        AutomationProperties.SetName(capture, label);
        layout.Children.Add(capture);
        layout.Children.Add(new TextBlock
        {
            Text = "Focus the field, then press your new shortcut.",
            FontSize = 11, Foreground = ui.Muted, Margin = new Thickness(0, 6, 0, 0)
        });

        layout.Children.Add(new TextBlock { Text = "Pill corner", Margin = new Thickness(0, 15, 0, 5) });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var corners = new Dictionary<Corner, Button>();
        foreach (var (position, name, arrow) in new[]
        {
            (Corner.TopLeft, "Top left", "↖"), (Corner.TopRight, "Top right", "↗"),
            (Corner.BottomLeft, "Bottom left", "↙"), (Corner.BottomRight, "Bottom right", "↘")
        })
        {
            var button = ui.CreateButton(name, 39, 29, keyboard: true);
            button.Content = arrow;
            button.Margin = new Thickness(0, 0, 4, 0);
            button.Click += (_, _) =>
            {
                corner = position;
                MarkCorners();
            };
            corners.Add(position, button);
            row.Children.Add(button);
        }
        MarkCorners();
        layout.Children.Add(row);

        var status = new TextBlock
        {
            Foreground = ui.Dark ? Ui.Brush(0xFFFFAEA9) : Ui.Brush(0xFFA02E2D),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed
        };
        layout.Children.Add(status);
        capture.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.Tab or Key.Escape) return;
            e.Handled = true;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
            var modifiers = (uint)Keyboard.Modifiers;
            var candidate = new Shortcut(modifiers, (uint)KeyInterop.VirtualKeyFromKey(key));
            if (!candidate.IsValid)
            {
                SetStatus("Use Ctrl or Alt with a letter, number, or function key. You can also add Shift.");
                return;
            }
            shortcut = candidate;
            capture.Text = shortcut.ToString();
            SetStatus(null);
        };

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0) };
        var cancel = ui.CreateButton("Cancel", 65, 29, keyboard: true);
        cancel.Content = "Cancel";
        cancel.ToolTip = null;
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Close();
        var apply = ui.CreateButton("Save", 65, 29, keyboard: true);
        apply.Content = "Save";
        apply.IsDefault = true;
        apply.ToolTip = null;
        apply.Background = ui.Selected;
        apply.Margin = new Thickness(5, 0, 0, 0);
        apply.Click += (_, _) =>
        {
            var error = save(shortcut, corner);
            if (error is null) Close();
            else SetStatus(error);
        };
        footer.Children.Add(cancel);
        footer.Children.Add(apply);
        layout.Children.Add(footer);
        Loaded += (_, _) => apply.Focus();

        void MarkCorners()
        {
            foreach (var (position, button) in corners)
                button.Background = position == corner ? ui.Selected : Brushes.Transparent;
        }

        void SetStatus(string? message)
        {
            status.Text = message;
            status.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
