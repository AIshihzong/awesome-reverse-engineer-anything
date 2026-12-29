using System; using System.Windows; using System.Windows.Controls; using System.Windows.Media;
public class Counter { public int Count { get; set; } }
public class Sel { public Counter Shapes { get; set; } }
/// <summary>Stands in for CorelDRAW so the toolbar button and docker can be looked at without it.</summary>
public class App2
{
    public string Scheme; public Counter Documents { get; set; } public Sel ActiveSelection { get; set; }
    public object GetApplicationPreferenceValue(string a, string b) { return Scheme; }
}
static class P
{
    [STAThread] static void Main()
    {
        var all = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var t in new[] { Tuple.Create("WindowScheme_Black", "#212121", 1), Tuple.Create("WindowScheme_LightestGrey", "#F0F0F0", 0) })
        {
            var app = new App2 { Scheme = t.Item1, Documents = new Counter { Count = 1 }, ActiveSelection = new Sel { Shapes = new Counter { Count = t.Item3 } } };
            var p = new StackPanel { Width = 300, Background = (Brush)new BrushConverter().ConvertFromString(t.Item2) };
            p.Children.Add(new CutterPlugin.ToolbarButton(app) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12) });
            p.Children.Add(new CutterPlugin.DockerPanel(app) { Height = 260, Margin = new Thickness(6) });
            all.Children.Add(p);
        }
        new Application().Run(new Window { Content = all, SizeToContent = SizeToContent.WidthAndHeight });
    }
}
