using System.Windows;
using HSReconnector.Core;

namespace HSReconnector;

/// <summary>WPF application entry point. Full bootstrap is wired up in <see cref="OnStartup"/>.</summary>
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppLog.Info("HSReconnector запускается");
    }
}
