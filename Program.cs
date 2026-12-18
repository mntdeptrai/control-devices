using System.Diagnostics;

namespace MirrorDevices;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--self-test"))
        {
            return SelfTest.Run();
        }

#if WINDOWS_GUI
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
#else
        return RunHeadlessHostAsync().GetAwaiter().GetResult();
#endif
    }

#if !WINDOWS_GUI
    private static async Task<int> RunHeadlessHostAsync()
    {
        var adbPath = ToolLocator.FindAdb();
        if (string.IsNullOrEmpty(adbPath))
        {
            Console.Error.WriteLine("adb not found on PATH or standard Android SDK paths.");
            return 1;
        }

        using var adb = new AdbClient(adbPath);
        var devices = await adb.ListDevicesAsync();
        var ready = devices.FirstOrDefault(d => string.Equals(d.State, "device", StringComparison.OrdinalIgnoreCase));
        if (ready is null)
        {
            Console.Error.WriteLine("No authorized Android/PDA USB device found.");
            return 1;
        }

        adb.OpenInputSession(ready.Serial);
        using var api = new ControlApiServer(17321, () => adb, () => ready.Serial);
        api.Start();
        Console.WriteLine($"MirrorDevices Control API listening on http://127.0.0.1:17321 for {ready.DisplayName}");

        Process? scrcpyProc = null;
        var scrcpyPath = ToolLocator.FindScrcpy();
        if (!string.IsNullOrEmpty(scrcpyPath))
        {
            scrcpyProc = Process.Start(new ProcessStartInfo
            {
                FileName = scrcpyPath,
                Arguments = $"--serial {ready.Serial} --no-audio --video-bit-rate 4M --max-fps 60 --stay-awake",
                UseShellExecute = false
            });
        }

        var tcs = new TaskCompletionSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            tcs.TrySetResult();
        };

        if (scrcpyProc is not null)
        {
            await Task.WhenAny(tcs.Task, scrcpyProc.WaitForExitAsync());
            try
            {
                if (!scrcpyProc.HasExited) scrcpyProc.Kill(true);
            }
            catch
            {
            }
            scrcpyProc.Dispose();
        }
        else
        {
            Console.WriteLine("scrcpy not found; running Control API only. Press Ctrl+C to exit.");
            await tcs.Task;
        }

        return 0;
    }
#endif
}
