namespace CloudView.TrayApp;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var singleInstanceMutex = new Mutex(true, @"Global\CloudView.TrayApp.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "CloudView Host is already running in the system tray.",
                "CloudView",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
            return;
        }

        ApplicationConfiguration.Initialize();
        bool startHidden = args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));
        Application.Run(new TrayApplicationContext(startHidden));
    }
}
