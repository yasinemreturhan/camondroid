namespace Telekadraj;

static class Program
{
    [STAThread]
    static void Main()
    {
        var data = Environment.GetEnvironmentVariable("TELEKADRAJ_DATA")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Telekadraj");
        var port = int.TryParse(Environment.GetEnvironmentVariable("TELEKADRAJ_PORT"), out var p) ? p : 45820;

        using var single = new Mutex(true, $@"Local\Telekadraj.App.{port}", out var first);
        if (!first) { MainForm.ShowRunning(); return; }

        Application.EnableVisualStyles();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.Run(new MainForm(data, port));
    }
}
