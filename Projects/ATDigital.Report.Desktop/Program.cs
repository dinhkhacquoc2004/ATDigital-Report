using System.Text;

namespace ATDigital.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var unattended = args.Contains("--export") || args.Contains("--verify");
        // A headless export has no Windows message loop to resume UI continuations.
        if (unattended) WindowsFormsSynchronizationContext.AutoInstall = false;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if (unattended) Console.OutputEncoding = new UTF8Encoding(false);
        AppSettings.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => { AppSettings.Log(e.Exception); MessageBox.Show(e.Exception.Message, "ATDigital Report", MessageBoxButtons.OK, MessageBoxIcon.Error); };
        try
        {
            if (!unattended) ApplicationConfiguration.Initialize();
            if (args.Contains("--use-sample-db")) AppSettings.UseSampleDatabase();
            var settings = AppSettings.LoadDatabase();
            var service = new ReportService(settings, AppSettings.LoadPassword(settings));
            if (unattended)
            {
                SynchronizationContext.SetSynchronizationContext(null);
                return CommandLine.RunAsync(service, args).GetAwaiter().GetResult();
            }
            var evidenceIndex = Array.IndexOf(args, "--out");
            var evidence = evidenceIndex >= 0 && evidenceIndex + 1 < args.Length ? Path.GetFullPath(args[evidenceIndex + 1]) : null;
            using var main = new MainForm(service, args.Contains("--ui-smoke"), evidence);
            CommandLine.AttachExport(main, service);
            Application.Run(main);
            return Environment.ExitCode;
        }
        catch (Exception error)
        {
            AppSettings.Log(error);
            if (args.Contains("--export") || args.Contains("--verify")) Console.Error.WriteLine(error.Message);
            else MessageBox.Show(error.Message, "ATDigital Report", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
