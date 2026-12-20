using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NetScopePLC;

public partial class InventoryWindow : Window
{
    private List<InventoryEntry> _entries = [];
    private ListCollectionView? _view;
    private InventoryTopology _topology = new([]);
    private InventoryTopology.Diagram? _diagram;
    private bool _showMap;
    private readonly DispatcherTimer _redraw = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(150) };

    public InventoryWindow()
    {
        InitializeComponent();
        Title = $"NetScope PLC {ReleaseUpdates.Current.ToString(3)}   ·   拓扑与本机急救";
        InitializeUpdates();
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _redraw.Tick += (_, _) => RenderView();
        Closed += (_, _) => _redraw.Stop();
        if (Environment.GetCommandLineArgs() is [_, "--example"]) ShowExample();
        else SetEntries([]);
    }

    private void Rescue_Click(object sender, RoutedEventArgs e)
        => new RescueWindow { Owner = this }.ShowDialog();

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "选择一个或多个区域清单", Filter = "设备清单 (*.csv;*.tsv)|*.csv;*.tsv", Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        var paths = dialog.FileNames;
        LoadButton.IsEnabled = false;
        ExampleButton.IsEnabled = false;
        LoadButton.Content = "读取中…";
        try
        {
            var data = await Task.Run(() =>
            {
                var rows = Inventory.ReadFiles(paths);
                return (rows, topology: new InventoryTopology(rows));
            });
            if (IsVisible) SetEntries(data.rows, data.topology);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            if (IsVisible) MessageBox.Show(this, ex.Message, "清单未载入，已保留原记录", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            LoadButton.IsEnabled = true;
            ExampleButton.IsEnabled = true;
            LoadButton.Content = "打开清单…";
        }
    }

    internal void ShowExample() => SetEntries(Inventory.Example());
    private void Example_Click(object sender, RoutedEventArgs e) => ShowExample();

    private void SetEntries(List<InventoryEntry> entries, InventoryTopology? topology = null)
    {
        _entries = entries;
        _topology = topology ?? new InventoryTopology(entries);
        _showMap = entries.Count <= InventoryTopology.ViewLimit && entries.Any(r => r.Upstream.Length > 0);
        SwitchButton.IsEnabled = entries.Count != 0;
        _view = null;
        AreaFilter.ItemsSource = new[] { "全部区域" }.Concat(entries.Select(x => x.Area).Distinct().Order()).ToArray();
        AreaFilter.SelectedIndex = 0;
        SubnetFilter.ItemsSource = new[] { "全部网段" }.Concat(entries.Select(x => x.Subnet).Distinct().Order()).ToArray();
        SubnetFilter.SelectedIndex = 0;
        SearchBox.Clear();
        _view = new ListCollectionView(entries);
        Records.ItemsSource = _view;
        Filter();
    }

    private void Area_Changed(object sender, SelectionChangedEventArgs e) => Filter();
    private void Search_Changed(object sender, TextChangedEventArgs e) => Filter(typing: true);

    private void Filter(bool typing = false)
    {
        if (_view is null) return;
        var search = SearchBox.Text.Trim();
        var area = AreaFilter.SelectedIndex > 0 ? AreaFilter.SelectedItem as string : null;
        var subnet = SubnetFilter.SelectedIndex > 0 ? SubnetFilter.SelectedItem as string : null;
        _view.Filter = item => item is InventoryEntry row && (area is null || row.Area == area)
            && (subnet is null || row.Subnet == subnet) && row.Matches(search);
        NoRecords.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoRecordsTitle.Text = _entries.Count == 0 ? "打开各区域的设备清单" : "没有符合条件的记录";
        NoRecordsHint.Visibility = _entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExampleButton.Visibility = NoRecordsHint.Visibility;
        RenderView(typing);
    }

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        _showMap = !_showMap;
        RenderView();
    }

    private void RenderView(bool typing = false)
    {
        _redraw.Stop();
        if (_view == null) return;
        SwitchButton.Content = _showMap ? "设备列表" : "网络拓扑";
        Records.Visibility = _showMap ? Visibility.Collapsed : Visibility.Visible;
        MapPanel.Visibility = _showMap ? Visibility.Visible : Visibility.Collapsed;
        MapActions.Visibility = TooLarge.Visibility = Visibility.Collapsed;
        DiagramImage.Source = null;
        _diagram = null;
        Summary.Text = $"显示 {_view.Count} / {_entries.Count} 条记录";
        if (!_showMap || _view.Count == 0) return;
        if (_view.Count > InventoryTopology.ViewLimit)
        {
            TooLarge.Text = $"请按区域、网段或关键字筛选至 {InventoryTopology.ViewLimit} 条以内，再查看拓扑。";
            TooLarge.Visibility = Visibility.Visible;
            return;
        }
        // 先清空旧图并更新计数，连续输入时只为最后一次筛选绘制大图。
        if (typing && _view.Count >= 80)
        {
            Summary.Text += "   ·   正在生成拓扑…";
            _redraw.Start();
            return;
        }
        _diagram = _topology.Layout(_view.Cast<InventoryEntry>().ToArray());
        DiagramImage.Source = TopologyDrawing.Draw(_diagram);
        MapActions.Visibility = Visibility.Visible;
        Summary.Text += $"   ·   {_diagram.Lines} 条上联   ·   {_diagram.Issues} 条待核对   ·   点击卡片查看记录";
        SetScale();
        Viewport.ScrollToHome();
    }

    private void Zoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => SetScale();

    private void SetScale()
    {
        if (_diagram == null) return;
        DiagramImage.Width = _diagram.Width * Zoom.Value;
        DiagramImage.Height = _diagram.Height * Zoom.Value;
    }

    private void Fit_Click(object sender, RoutedEventArgs e)
    {
        if (_diagram != null) Zoom.Value = Math.Clamp((Viewport.ViewportWidth - 12) / _diagram.Width, Zoom.Minimum, Zoom.Maximum);
    }

    private void Diagram_Click(object sender, MouseButtonEventArgs e)
    {
        if (_diagram == null) return;
        var p = e.GetPosition(DiagramImage);
        var node = _diagram.Nodes.FirstOrDefault(n => new Rect(n.X, n.Y, InventoryTopology.CardWidth,
            InventoryTopology.CardHeight).Contains(p.X / Zoom.Value, p.Y / Zoom.Value));
        if (node == null) return;
        _showMap = false;
        RenderView();
        Records.SelectedItem = node.Row;
        Records.ScrollIntoView(node.Row);
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (DiagramImage.Source is not DrawingImage image) return;
        var dialog = new SaveFileDialog { FileName = "区域网络拓扑.png", Filter = "PNG 图片|*.png" };
        if (dialog.ShowDialog(this) != true) return;
        try { TopologyDrawing.Export(image, dialog.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Runtime.InteropServices.ExternalException or ArgumentException)
        {
            MessageBox.Show(this, ex.Message, "导出失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Template_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { FileName = "区域设备台账示例.csv", Filter = "CSV 文件|*.csv" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using var sample = Inventory.OpenExample();
            using var output = File.Create(dialog.FileName);
            sample.CopyTo(output);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
