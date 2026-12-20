using System.Windows;
using Peel.Core;
using Peel.UI;

namespace Peel;

public partial class App : Application
{
    private SingleInstanceIpc? _ipc;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var payload = SingleInstanceIpc.ParseArgs(e.Args);
        bool allowMulti = e.Args.Any(a => a.Equals("--allow-multi", StringComparison.OrdinalIgnoreCase));

        if (!allowMulti)
        {
            _ipc = new SingleInstanceIpc();
            if (!_ipc.IsPrimaryInstance)
            {
                // Forward Explorer multi-select or secondary launch into the running primary window and exit cleanly
                _ipc.ForwardToPrimary(payload);
                _ipc.Dispose();
                Shutdown(0);
                return;
            }
        }

        var win = new MainWindow(payload);
        MainWindow = win;

        if (_ipc != null)
        {
            _ipc.PayloadReceived += incoming => win.EnqueueExternalLaunch(incoming);
            _ipc.StartListening();
        }

        win.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _ipc?.Dispose();
        base.OnExit(e);
    }
}
