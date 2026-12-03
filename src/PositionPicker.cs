using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace HomeShelves
{
    // A small picture of the screen Start opens on, with the quick search panel drawn where it will open. Clicking
    // picks the position whose panel is nearest; hovering shows where that would be.
    internal class PositionPicker : StackPanel
    {
        private static readonly QuickSearchPosition[] Positions =
        {
            QuickSearchPosition.Top, QuickSearchPosition.Middle, QuickSearchPosition.Centre,
            QuickSearchPosition.LowerMiddle, QuickSearchPosition.Bottom
        };
        private static readonly string[] Names = { "At the top", "Upper middle", "Middle", "Lower middle", "At the bottom" };

        private const double PreviewWidth = 280;

        private readonly ScreenLayout _layout;
        private readonly double _fullHeight;
        private readonly double _k; // preview units per physical pixel
        private readonly Canvas _canvas = new Canvas();
        private readonly Border _selectedPanel;
        private readonly Border _hoverPanel;
        private readonly TextBlock _label = new TextBlock { Margin = new Thickness(0, 6, 0, 0) };
        private readonly Action<QuickSearchPosition> _changed;
        private int _selected;

        public PositionPicker(HomeShelvesPlugin plugin, QuickSearchPosition current, Action<QuickSearchPosition> changed)
        {
            _changed = changed;
            _label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            _layout = ScreenLayout.ForMonitor(ScreenLayout.StartMonitor());
            if (_layout == null)
            {
                Children.Add(_label);
                _label.Text = "The screen couldn't be read.";
                return;
            }
            _fullHeight = QuickSearchWindow.FullPanelHeight(plugin);
            _k = PreviewWidth / _layout.Monitor.Width;
            _selected = Math.Max(0, Array.IndexOf(Positions, current == QuickSearchPosition.Start ? QuickSearchPosition.Bottom : current));

            _canvas.Width = PreviewWidth;
            _canvas.Height = _layout.Monitor.Height * _k;
            _canvas.Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            _canvas.ClipToBounds = true;
            _canvas.Cursor = Cursors.Hand;
            _canvas.HorizontalAlignment = HorizontalAlignment.Left;

            if (!_layout.Taskbar.IsEmpty)
            {
                var bar = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)) };
                Place(bar, _layout.Taskbar);
                _canvas.Children.Add(bar);
            }
            _hoverPanel = Panel();
            _hoverPanel.Visibility = Visibility.Collapsed;
            _selectedPanel = Panel();
            _canvas.Children.Add(_selectedPanel);
            _canvas.Children.Add(_hoverPanel);

            _canvas.MouseMove += (s, e) => ShowHover(Nearest(e.GetPosition(_canvas).Y));
            _canvas.MouseLeave += (s, e) => ShowHover(-1);
            _canvas.MouseLeftButtonDown += (s, e) =>
            {
                _selected = Nearest(e.GetPosition(_canvas).Y);
                Draw(_selectedPanel, _selected);
                ShowHover(-1);
                _changed(Positions[_selected]);
                e.Handled = true;
            };

            Children.Add(new Border
            {
                Child = _canvas,
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Left
            });
            Children.Add(_label);
            Draw(_selectedPanel, _selected);
            ShowHover(-1);
        }

        // The panel as drawn: the search bar solid, the space a full list takes lighter.
        private static Border Panel()
        {
            var bar = new Border { Height = 4, Background = new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)), CornerRadius = new CornerRadius(2, 2, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            return new Border
            {
                Child = bar,
                Background = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)),
                CornerRadius = new CornerRadius(2)
            };
        }

        private ScreenRect PanelRect(int index)
        {
            var width = _layout.Px(ScreenLayout.QuickSearchWidth - ScreenLayout.Shadow * 2);
            var left = _layout.Area.Left + (_layout.Area.Width - width) / 2;
            var top = _layout.PanelTop(Positions[index], _fullHeight);
            return new ScreenRect { Left = left, Top = top, Right = left + width, Bottom = top + _layout.Px(_fullHeight) };
        }

        private void Place(FrameworkElement element, ScreenRect rect)
        {
            Canvas.SetLeft(element, (rect.Left - _layout.Monitor.Left) * _k);
            Canvas.SetTop(element, (rect.Top - _layout.Monitor.Top) * _k);
            element.Width = rect.Width * _k;
            element.Height = rect.Height * _k;
        }

        private void Draw(FrameworkElement element, int index) => Place(element, PanelRect(index));

        private int Nearest(double previewY)
        {
            var y = _layout.Monitor.Top + previewY / _k;
            // Measured from each panel's middle, so a click lands on the panel it's inside.
            return Enumerable.Range(0, Positions.Length)
                .OrderBy(i => { var r = PanelRect(i); return Math.Abs((r.Top + r.Bottom) / 2.0 - y); })
                .First();
        }

        // While hovering another position, that one is drawn like the chosen one and the chosen one fades to an
        // outline, so there's only ever one panel to look at.
        private void ShowHover(int index)
        {
            var hovering = index >= 0 && index != _selected;
            SetFaded(_selectedPanel, hovering);
            _hoverPanel.Visibility = hovering ? Visibility.Visible : Visibility.Collapsed;
            if (hovering)
                Draw(_hoverPanel, index);
            _label.Text = hovering ? Names[_selected] + "  →  " + Names[index] : Names[_selected];
        }

        private static void SetFaded(Border panel, bool faded)
        {
            panel.Background = new SolidColorBrush(Color.FromArgb(faded ? (byte)0 : (byte)0x50, 0xFF, 0xFF, 0xFF));
            panel.BorderBrush = new SolidColorBrush(Color.FromArgb(faded ? (byte)0x50 : (byte)0xB0, 0xFF, 0xFF, 0xFF));
            panel.Child.Visibility = faded ? Visibility.Hidden : Visibility.Visible;
        }
    }
}
