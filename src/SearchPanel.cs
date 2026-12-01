using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace HomeShelves
{
    // The search bar: a rounded panel with the search field on top and the results below it. Collapsed it's just the
    // bar; expanded the same panel grows down with the results. The quick search window and Home both use it.
    internal class SearchPanel : Border
    {
        public readonly TextBox Box;
        public readonly SearchList List;
        private readonly StackPanel _results;
        private readonly System.Windows.Media.Effects.DropShadowEffect _shadow =
            new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 };

        // fontSize: the search text; large for the floating window, smaller for Home's header.
        public SearchPanel(HomeShelvesPlugin plugin, Action close, double fontSize, Thickness padding)
        {
            var icon = new TextBlock
            {
                Text = "",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = fontSize * 0.85,
                VerticalAlignment = VerticalAlignment.Center,
                // Left edge matches the result icons, caption and hint (row padding 10).
                Margin = new Thickness(10, 0, fontSize * 0.6, 0)
            };
            SearchList.Theme(icon, TextBlock.ForegroundProperty, "TextBrushDarker", SearchList.Dim);

            Box = new TextBox { FontSize = fontSize, BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            SearchList.Theme(Box, Control.ForegroundProperty, "TextBrush", Brushes.White);
            SearchList.Theme(Box, TextBoxBase.CaretBrushProperty, "TextBrush", Brushes.White);

            var row = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            row.Children.Add(Box);

            List = new SearchList(plugin, () => Box.Text, close);
            _results = new StackPanel { Visibility = Visibility.Collapsed };
            _results.Children.Add(new Border { Height = 1, Margin = new Thickness(10, padding.Bottom, 10, 4), Background = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)) });
            _results.Children.Add(List.Caption);
            _results.Children.Add(List.Rows);
            _results.Children.Add(List.Hint);

            var stack = new StackPanel();
            stack.Children.Add(row);
            stack.Children.Add(_results);
            Child = stack;
            Padding = padding;
            CornerRadius = new CornerRadius(10);
            BorderThickness = new Thickness(1);
            SearchList.Theme(this, BackgroundProperty, "PopupBackgroundBrush", new SolidColorBrush(Color.FromRgb(0x1C, 0x1F, 0x26)));
            SearchList.Theme(this, BorderBrushProperty, "PopupBorderBrush", new SolidColorBrush(Color.FromRgb(0x3A, 0x40, 0x4C)));
        }

        public bool Expanded
        {
            get => _results.Visibility == Visibility.Visible;
            set
            {
                _results.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                Effect = value ? _shadow : null;
            }
        }
    }
}
