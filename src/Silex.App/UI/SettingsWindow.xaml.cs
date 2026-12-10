using System.Windows;
using System.Windows.Interop;
using Silex.App.Interop;
using Silex.App.ViewModels;

namespace Silex.App.UI;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;

    public SettingsWindow(SettingsViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = vm;
        vm.RefreshMonitors();
        Closed += (_, _) => _vm.Flush();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
    }
}
