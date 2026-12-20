using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace NetScopePLC;

internal static class TopologyProgram
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool checkLocal = args is ["--check-local"];
        bool test = args is ["--self-test"] || checkLocal;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var app = new App();
            app.InitializeComponent();
            app.StartupUri = new Uri("InventoryWindow.xaml", UriKind.Relative);
            if (!test) return app.Run();

            var window = new InventoryWindow();
            var rescue = new RescueWindow();
            if (rescue.RepairButton.IsEnabled || rescue.SaveButton.IsEnabled || rescue.RestoreButton.IsEnabled)
                return 6;
            if (checkLocal)
            {
                rescue.ReloadAdapters();
                if (rescue.Adapters.Items.Count == 0) return 8;
                for (var i = 0; i < rescue.Adapters.Items.Count; i++)
                {
                    rescue.Adapters.SelectedIndex = i;
                    if (rescue.LinkValue.Text == "—") continue;
                    var id = (Guid)rescue.Adapters.SelectedValue;
                    var state = WindowsNetwork.Read(id);
                    if (state.Ready && !state.Multiple)
                        state.Capture(WindowsNetwork.ReadDnsOverride(id));
                    rescue.ReloadAdapters();
                    return rescue.Adapters.SelectedValue is Guid selected && selected == id && rescue.LinkValue.Text != "—" ? 0 : 9;
                }
                return 10;
            }
            if (!window.CheckUpdateDisplay()) return 7;
            window.ShowExample();

            // Verify packaged resources and the real WPF drawing without opening a window.
            if (window.Records.Items.Count != 8 || !window.Summary.Text.Contains("6 条上联")
                || window.DiagramImage.Source is not DrawingImage map || OfflineDb.VendorFor("00:BC:99:00:00:01") == null
                || OfflineDb.InventoryHostLabel("CAM-2") == null) return 2;
            var output = Path.Combine(Path.GetTempPath(), $"NetScope-{Guid.NewGuid():N}.png");
            try
            {
                TopologyDrawing.Export(map, output);
                if (new FileInfo(output).Length < 1000) return 3;
            }
            finally { File.Delete(output); }
            window.SearchBox.Text = "相机";
            if (window.Records.Items.Count != 2 || !window.Summary.Text.Contains("0 条上联")) return 4;
            window.SearchBox.Text = "empty-filter-test";
            return window.Records.Items.Count == 0 && window.DiagramImage.Source == null ? 0 : 5;
        }
        catch (Exception ex)
        {
            if (test) Console.Error.WriteLine(ex);
            else MessageBox.Show(ex.Message, "无法打开设备台账", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
