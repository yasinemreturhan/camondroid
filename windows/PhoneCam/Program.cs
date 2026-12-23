namespace PhoneCam;

static class Program
{
    [STAThread]
    static void Main()
    {
        var data = Environment.GetEnvironmentVariable("PHONECAM_DATA")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneCam");
        var port = int.TryParse(Environment.GetEnvironmentVariable("PHONECAM_PORT"), out var p) ? p : 45820;

        using var single = new Mutex(true, $@"Local\PhoneCam.App.{port}", out var first);
        if (!first) { MainForm.ShowRunning(); return; }

        Application.EnableVisualStyles();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.Run(new MainForm(data, port));
    }
}
