// Auswahlfenster "Andere App oder Website": alle Apps, die Windows kennt (auch installierte Web-Apps), mit Suche.
// Eine eingetippte Adresse steht als Webseite ganz oben.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinNative;

// Eine App aus der Liste von Windows (shell:AppsFolder); Web: in Chrome oder Edge installierte Web-App, WebId: ihre Kennung dort
sealed class PcApp { public string Id, Name, WebId; public bool Web; }

public sealed class PickRow : INotifyPropertyChanged
{
    internal PcApp App; internal string Url; ImageSource icon; public event PropertyChangedEventHandler PropertyChanged;
    public string Name { get; set; }
    public string Kind { get; set; }
    public string Glyph { get; set; }
    public ImageSource Icon { get { return icon; } set { icon = value; if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Icon")); } }
    public override string ToString() { return Kind == "" ? Name : Name + ", " + Kind; }      // fuer die Sprachausgabe
}

sealed class Picker : Window
{
    public Action<PcApp> Picked; public Action<string> Site;
    readonly TextBox find = new TextBox(); readonly ListBox list = new ListBox(); readonly TextBlock none; readonly Button ok; readonly string phone, now; List<PickRow> rows = new List<PickRow>(); bool typed; volatile bool closed; static Picker last;

    const string Styles = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='bar' TargetType='ScrollBar'><Setter Property='Width' Value='10'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
    <Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='Transparent'><Border Width='4' CornerRadius='2' Background='{DynamicResource thumb}'/></Border></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>
  </ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='row' TargetType='ListBoxItem'><Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
    <Border x:Name='b' CornerRadius='4' Margin='0,1' Height='40' Background='Transparent'><Grid><Border x:Name='m' Width='3' Height='16' CornerRadius='1.5' HorizontalAlignment='Left' Background='{DynamicResource accent}' Visibility='Hidden'/><ContentPresenter VerticalAlignment='Center' Margin='12,0'/></Grid></Border>
    <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource press}'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource hover}'/><Setter TargetName='m' Property='Visibility' Value='Visible'/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter></Style>
  <DataTemplate x:Key='item'><DockPanel>
    <Grid Width='24' Height='24' Margin='0,0,12,0'><TextBlock Text='{Binding Glyph}' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='18' Foreground='{DynamicResource soft}' HorizontalAlignment='Center' VerticalAlignment='Center'/><Image Source='{Binding Icon}' RenderOptions.BitmapScalingMode='HighQuality'/></Grid>
    <TextBlock DockPanel.Dock='Right' Text='{Binding Kind}' Foreground='{DynamicResource soft}' FontSize='12' Margin='12,0,4,0' VerticalAlignment='Center'/>
    <TextBlock Text='{Binding Name}' Foreground='{DynamicResource text}' FontSize='14' TextTrimming='CharacterEllipsis' VerticalAlignment='Center'/>
  </DockPanel></DataTemplate>
  <ControlTemplate x:Key='list' TargetType='ListBox'><ScrollViewer Focusable='False' CanContentScroll='True' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'><ItemsPresenter/></ScrollViewer></ControlTemplate>
  <ControlTemplate x:Key='box' TargetType='TextBox'><Border x:Name='b' CornerRadius='4' Background='{DynamicResource field}' BorderBrush='{DynamicResource stroke}' BorderThickness='1'><Grid><ScrollViewer x:Name='PART_ContentHost' Margin='8,0' VerticalAlignment='Center'/><Border x:Name='u' VerticalAlignment='Bottom' Height='1' Background='{DynamicResource line}'/></Grid></Border>
    <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='u' Property='Height' Value='2'/><Setter TargetName='u' Property='Background' Value='{DynamicResource accent}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>
</ResourceDictionary>";

    // phone: Name der Handy-App, now: Kennung der bisher zugeordneten App
    public Picker(string phone, List<PcApp> apps, string now)
    {
        if (last != null) last.Close(); last = this; this.phone = phone; this.now = now;
        Title = Lang.T("Vorschlag öffnen mit", "Open suggestion with"); Width = 460; Height = 600; MinWidth = 360; MinHeight = 360; WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = Look.Page; Foreground = Look.Text; FontFamily = Look.Font; UseLayoutRounding = true;
        var res = (ResourceDictionary)XamlReader.Parse(Styles); foreach (var p in new Dictionary<string, Brush> { { "text", Look.Text }, { "soft", Look.Soft }, { "hover", Look.Hover }, { "press", Look.Press }, { "accent", Look.Accent }, { "thumb", Look.Thumb }, { "field", Look.Field }, { "stroke", Look.Stroke }, { "line", Look.FieldLine } }) res[p.Key] = p.Value;
        Resources = res; Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = res["bar"];

        var head = Look.Label(Lang.T("Womit soll „" + phone + "“ am PC öffnen?", "What should “" + phone + "” open with on this PC?"), 20, 28, Look.Title, FontWeights.SemiBold, Look.Text); head.TextWrapping = TextWrapping.Wrap;
        var hint = Look.Label(Lang.T("App suchen oder Webadresse eingeben", "Search for an app or enter a web address"), 14, 20, Look.Font, FontWeights.Normal, Look.Soft); hint.Margin = new Thickness(0, 4, 0, 8);
        find.Template = (ControlTemplate)res["box"]; find.Height = 32; find.FontSize = 14; find.Foreground = find.CaretBrush = Look.Text; System.Windows.Automation.AutomationProperties.SetName(find, hint.Text);
        find.TextChanged += delegate { typed = true; Filter(); }; find.PreviewKeyDown += Keys;
        list.Template = (ControlTemplate)res["list"]; list.ItemContainerStyle = (Style)res["row"]; list.ItemTemplate = (DataTemplate)res["item"]; list.Background = Brushes.Transparent; list.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        list.MouseDoubleClick += delegate (object o, MouseButtonEventArgs e) { var d = e.OriginalSource as DependencyObject; while (d is Visual && !(d is ListBoxItem)) d = VisualTreeHelper.GetParent(d); if (d is ListBoxItem) Take(); }; list.SelectionChanged += delegate { ok.IsEnabled = list.SelectedItem != null; ok.Opacity = ok.IsEnabled ? 1 : .4; };
        none = Look.Label("", 14, 20, Look.Font, FontWeights.Normal, Look.Soft); none.HorizontalAlignment = HorizontalAlignment.Center; none.VerticalAlignment = VerticalAlignment.Center; none.IsHitTestVisible = false;
        ok = Look.Flat(Lang.T("Übernehmen", "Apply"), Lang.T("Übernehmen", "Apply"), Look.Accent, Look.Accent, 4); ok.Foreground = Look.OnAccent; ok.IsDefault = true; ok.Click += delegate { Take(); };
        Button no = Look.Flat(Lang.T("Abbrechen", "Cancel"), Lang.T("Abbrechen", "Cancel"), Look.Field, Look.Hover, 4); no.IsCancel = true; no.Click += delegate { Close(); };
        foreach (Button b in new[] { ok, no }) { b.Height = 32; b.FontSize = 14; }

        var foot = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 16, 0, 0) }; ok.Margin = new Thickness(0, 0, 4, 0); no.Margin = new Thickness(4, 0, 0, 0); foot.Children.Add(ok); foot.Children.Add(no);
        var top = new StackPanel(); top.Children.Add(head); top.Children.Add(hint); top.Children.Add(find); top.Margin = new Thickness(0, 0, 0, 8);
        var mid = new Grid(); mid.Children.Add(list); mid.Children.Add(none);
        var all = new DockPanel { Margin = new Thickness(24, 16, 24, 24) }; DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); all.Children.Add(top); all.Children.Add(foot); all.Children.Add(mid); Content = all;
        SourceInitialized += delegate { Win.SetDarkTitleBar(new WindowInteropHelper(this).Handle, Look.Dark); }; Loaded += delegate { find.Focus(); }; Closed += delegate { closed = true; if (last == this) last = null; };
        Fill(apps);
    }

    // Reihenfolge: bisherige Zuordnung, dann was so heisst wie die Handy-App, dann nach Namen
    static string Plain(string s) { return Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}]", ""); }
    int Rank(PcApp a) { string x = Plain(a.Name), y = Plain(phone); return a.Id == now ? 0 : x == y ? 1 : x.Length > 2 && y.Length > 2 && (x.Contains(y) || y.Contains(x)) ? 2 : 3; }
    public void Fill(List<PcApp> apps)
    {
        if (closed || rows.Count > 0 && new HashSet<string>(rows.Select(r => r.App.Id)).SetEquals(apps.Select(a => a.Id))) return; var old = rows.ToDictionary(r => r.App.Id, r => r.Icon);
        rows = apps.OrderBy(a => Rank(a)).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(a => new PickRow { App = a, Name = a.Name, Kind = a.Web ? "Web-App" : "", Glyph = "" }).ToList();
        foreach (PickRow r in rows) { ImageSource i; if (old.TryGetValue(r.App.Id, out i)) r.Icon = i; }
        Filter(); var todo = rows.Where(r => r.Icon == null).ToArray(); if (todo.Length == 0) return;
        var t = new Thread(delegate () { foreach (PickRow r in todo) { if (closed) return; PickRow row = r; ImageSource i = Picture(r.App.Id); if (i != null) Dispatcher.BeginInvoke((Action)delegate { row.Icon = i; }); } }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start();
    }
    internal static string Address(string text)
    {
        Match m = Regex.Match(text.Trim(), @"^(?:https?://)?((?:[\w-]+\.)+[a-z]{2,}(?::\d+)?(?:[/?#]\S*)?)$", RegexOptions.IgnoreCase); Uri u; return m.Success && Uri.TryCreate("https://" + m.Groups[1].Value, UriKind.Absolute, out u) ? u.AbsoluteUri : null;
    }
    void Filter()
    {
        string[] words = find.Text.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); string url = Address(find.Text);
        List<PickRow> l = rows.Where(r => words.All(w => r.Name.ToLowerInvariant().Contains(w))).ToList(); if (url != null) l.Insert(0, new PickRow { Url = url, Name = url, Kind = "Website", Glyph = "\uE774" });
        list.ItemsSource = l; none.Text = l.Count > 0 ? "" : rows.Count == 0 ? Lang.T("Apps werden gesucht …", "Looking for apps …") : Lang.T("Keine App gefunden", "No app found");
        list.SelectedIndex = l.Count > 0 && (typed && find.Text.Trim() != "" || l[0].App != null && Rank(l[0].App) < 3) ? 0 : -1; ok.IsEnabled = list.SelectedItem != null; ok.Opacity = ok.IsEnabled ? 1 : .4; if (l.Count > 0) list.ScrollIntoView(l[0]);
    }
    void Keys(object o, KeyEventArgs e)
    {
        int step = e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : e.Key == Key.PageDown ? 8 : e.Key == Key.PageUp ? -8 : 0; if (step == 0 || list.Items.Count == 0) return;
        list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + step)); list.ScrollIntoView(list.SelectedItem); e.Handled = true;
    }
    void Take()
    {
        var r = list.SelectedItem as PickRow; if (r == null) return; Close(); if (r.Url != null) Site(r.Url); else Picked(r.App);
    }

    // Symbol, wie es Windows im Startmenue zeigt
    [StructLayout(LayoutKind.Sequential)] struct Size32 { public int X, Y; }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IImages { [PreserveSig] int GetImage(Size32 size, int flags, out IntPtr bitmap); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string path, IntPtr bind, [In] ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IImages item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    static ImageSource Picture(string id)
    {
        try
        {
            IImages f; Guid iid = typeof(IImages).GUID; SHCreateItemFromParsingName("shell:AppsFolder\\" + id, IntPtr.Zero, ref iid, out f); IntPtr h; if (f.GetImage(new Size32 { X = 48, Y = 48 }, 4, out h) != 0) return null;
            try
            {
                BitmapSource s = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); int w = s.PixelWidth, n = s.PixelHeight; if (s.Format.BitsPerPixel != 32) { s.Freeze(); return s; }
                var px = new byte[w * n * 4]; s.CopyPixels(px, w * 4, 0); BitmapSource b = BitmapSource.Create(w, n, 96, 96, PixelFormats.Pbgra32, null, px, w * 4); b.Freeze(); return b;      // Windows liefert vormultiplizierte Farben
            }
            finally { DeleteObject(h); }
        }
        catch { return null; }
    }
}
