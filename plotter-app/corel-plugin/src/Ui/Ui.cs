using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CutterPlugin
{
    /// <summary>Colours, icons and small controls shared by the CorelDRAW panel and the cutter window.</summary>
    static class Ui
    {
        public static ResourceDictionary Styles()
        {
            using (var s = typeof(Ui).Assembly.GetManifestResourceStream("Theme.xaml")) return (ResourceDictionary)XamlReader.Load(s);
        }

        public static void Paint(ResourceDictionary r, bool dark)
        {
            string[] names = { "Back", "Panel", "Field", "Line", "Text", "Dim", "Accent", "OnAccent", "Hover", "CutLine" };
            string[] colours = dark
                ? new[] { "#262626", "#323232", "#1F1F1F", "#555555", "#F0F0F0", "#A8A8A8", "#0A6CC9", "#FFFFFF", "#454545", "#FF6B5E" }
                : new[] { "#E9E9E9", "#F5F5F5", "#FFFFFF", "#B4B4B4", "#1E1E1E", "#666666", "#0A64BD", "#FFFFFF", "#D9E7F5", "#D02A1E" };
            for (int i = 0; i < names.Length; i++)
            {
                var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colours[i])); b.Freeze();
                r[names[i]] = b;
            }
        }

        // Drawn on a 24 x 24 grid.
        public const string Blade = "M13.5,3.5 L20.5,10.5 L12.5,16 L8,11.5 Z M7,13 L11,17 L4,20 Z",
            Plotter = "M3,8 H21 V14 H3 Z M7,8 V4 H17 V8 M6,14 V20 M18,14 V20 M4,20 H8 M16,20 H20 M10,11 H14",
            Sliders = "M4,7 H9 M13,7 H20 M4,17 H12 M16,17 H20 M9,7 A2,2 0 1 1 13,7 A2,2 0 1 1 9,7 M12,17 A2,2 0 1 1 16,17 A2,2 0 1 1 12,17",
            Refresh = "M19,12 A7,7 0 1 1 16.5,6.6 M17,2.5 V7 H12.5",
            Folder = "M3,6 H9 L11,8.5 H21 V19 H3 Z",
            Square = "M5,9 V5 H9 M15,5 H19 V9 M19,15 V19 H15 M9,19 H5 V15",
            Shapes = "M4,4 H14 V14 H4 Z M10,17 V20 H20 V10 H17",
            Window = "M3,5 H21 V19 H3 Z M3,9 H21",
            Stop = "M6,6 H18 V18 H6 Z";

        public static FrameworkElement Icon(string data, string brush, double size)
        {
            var p = new Path { Data = Geometry.Parse(data), StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            p.SetResourceReference(Shape.StrokeProperty, brush);
            var c = new Canvas { Width = 24, Height = 24 }; c.Children.Add(p);
            return new Viewbox { Width = size, Height = size, Child = c, VerticalAlignment = VerticalAlignment.Center };
        }

        public static TextBlock Text(string t, string brush = "Text", double size = 12, bool bold = false)
        {
            var b = new TextBlock { Text = t, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            b.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return b;
        }

        public static FrameworkElement IconText(string icon, string text, string brush, double iconSize, double size, bool bold)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(Icon(icon, brush, iconSize));
            var t = Text(text, brush, size, bold); t.Margin = new Thickness(6, 0, 0, 0); t.TextWrapping = TextWrapping.NoWrap;
            p.Children.Add(t);
            return p;
        }

        public static Button Button(string style, string icon, string text, string tip = null)
        {
            bool primary = style == "Primary";
            var b = new Button { Content = IconText(icon, text, primary ? "OnAccent" : "Text", primary ? 20 : 16, primary ? 14 : 12, primary), ToolTip = tip };
            b.SetResourceReference(FrameworkElement.StyleProperty, style);
            return b;
        }
    }

    /// <summary>Number field with up and down arrows.</summary>
    class NumBox : Border
    {
        readonly TextBox box = new TextBox();
        readonly double min, max, step; readonly string format; double value;
        public event Action Changed;
        public NumBox(double min, double max, double value, double step, int places)
        {
            this.min = min; this.max = max; this.step = step; format = "F" + places;
            Width = 84; Height = 28; CornerRadius = new CornerRadius(3); BorderThickness = new Thickness(1);
            SetResourceReference(BackgroundProperty, "Field"); SetResourceReference(BorderBrushProperty, "Line");
            var arrows = new UniformGrid { Columns = 1 };
            arrows.Children.Add(Arrow("M0,4 L7,4 L3.5,0 Z", 1)); arrows.Children.Add(Arrow("M0,0 L7,0 L3.5,4 Z", -1));
            var d = new DockPanel(); DockPanel.SetDock(arrows, Dock.Right); d.Children.Add(arrows); d.Children.Add(box); Child = d;
            Value = value;
            box.LostKeyboardFocus += (s, e) => Commit();
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) Commit();
                if (e.Key == Key.Up || e.Key == Key.Down) { Commit(); Value += e.Key == Key.Up ? this.step : -this.step; e.Handled = true; }
            };
            IsEnabledChanged += (s, e) => Opacity = IsEnabled ? 1 : 0.4;
        }
        RepeatButton Arrow(string data, int direction)
        {
            var b = new RepeatButton { Content = Geometry.Parse(data) };
            b.SetResourceReference(StyleProperty, "Spin");
            b.Click += (s, e) => { Commit(); Value += direction * step; };
            return b;
        }
        public void Commit()
        {
            double v;
            string t = box.Text.Trim().Replace(',', '.');
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v)) Value = v; else Value = value;
        }
        public double Value
        {
            get { return value; }
            set
            {
                double v = double.Parse(Math.Max(min, Math.Min(max, value)).ToString(format, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                bool changed = v != this.value; this.value = v;
                box.Text = v.ToString(format, CultureInfo.InvariantCulture);
                if (changed && Changed != null) Changed();
            }
        }
    }
}
