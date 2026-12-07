using System.IO;
using System.Runtime.InteropServices;

namespace Eiviz.Host;

internal static class HostLog
{
    internal static event Action<string>? LineWritten;

    internal static string DirectoryPath => HostPaths.LocalData;

    internal static string HostFilePath => Path.Combine(DirectoryPath, "eiviz-host.log");

    internal static string MixerFilePath => Path.Combine(DirectoryPath, "eiviz-mixer.log");

    internal static void Install()
    {
        Directory.CreateDirectory(DirectoryPath);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                WriteCrash(ex, "appdomain");
            else
                Write("ERROR", args.ExceptionObject?.ToString() ?? "unhandled");
            TryWriteMinidump();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteException(args.Exception);
            args.SetObserved();
        };
        Write("INFO", "host log init");
    }

    internal static void Write(string level, string message)
    {
        var line = $"{DateTime.UtcNow:O} {level} {message}{Environment.NewLine}";
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.AppendAllText(HostFilePath, line);
            if (level is "ERROR")
                File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "host-error.txt"), line);
            LineWritten?.Invoke(line.TrimEnd('\r', '\n'));
        }
        catch
        {
            // Logging must not throw back into the mixer/UI path.
        }
    }

    internal static void WriteException(Exception ex) => Write("ERROR", ex.ToString());

    /// <param name="where">
    /// The path the crash came through: a startup failure, the UI thread's unhandled
    /// exception, or a thread the runtime caught on the way out. The same exception
    /// type means something different on each, so the log has to say which.
    /// </param>
    internal static void WriteCrash(Exception ex, string where)
    {
        // The header is how a crash is recognised later: the type, the HRESULT, the
        // message and the build that produced it. A XAML load failure keeps its whole
        // detail in the HRESULT and leaves the message at "XAML parsing failed.", so the
        // stack alone cannot say which failure it was.
        var header = DescribeCrash(ex, where);
        Write("ERROR", header);
        Write("ERROR", ex.ToString());
        try
        {
            File.AppendAllText(
                Path.Combine(DirectoryPath, "eiviz-crash.log"),
                header + Environment.NewLine + ex + Environment.NewLine);
        }
        catch
        {
        }
    }

    private static string DescribeCrash(Exception ex, string where)
    {
        var text = new System.Text.StringBuilder("crash managed");
        text.Append(" where=").Append(where)
            .Append(" type=").Append(ex.GetType().FullName)
            .Append(" hresult=0x").Append(ex.HResult.ToString("X8"))
            .Append(" version=").Append(HostVersion.Display)
            .Append(" message=\"").Append(OneLine(ex.Message)).Append('"');
        // An inner exception is the one that usually says what actually failed; keep its
        // HRESULT too, because ToString() drops it.
        for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
        {
            text.AppendLine()
                .Append("  inner type=").Append(inner.GetType().FullName)
                .Append(" hresult=0x").Append(inner.HResult.ToString("X8"))
                .Append(" message=\"").Append(OneLine(inner.Message)).Append('"');
        }
        return text.ToString();
    }

    /// A header has to stay one entry even when a driver hands us a message with newlines.
    private static string OneLine(string text) =>
        text.ReplaceLineEndings(" ").Replace('"', '\'');

    private static void TryWriteMinidump()
    {
        try
        {
            var path = Path.Combine(DirectoryPath, "eiviz-crash.dmp");
            using var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
            MiniDumpWriteDump(
                NativeMethods.GetCurrentProcess(),
                NativeMethods.GetCurrentProcessId(),
                file.SafeFileHandle,
                0,
                nint.Zero,
                nint.Zero,
                nint.Zero);
        }
        catch
        {
        }
    }

    [DllImport("dbghelp.dll", SetLastError = true)]
    private static extern bool MiniDumpWriteDump(
        nint process,
        uint processId,
        Microsoft.Win32.SafeHandles.SafeFileHandle file,
        uint dumpType,
        nint exceptionParam,
        nint userStreamParam,
        nint callbackParam);

    private static class NativeMethods
    {
        [DllImport("kernel32.dll")]
        internal static extern nint GetCurrentProcess();

        [DllImport("kernel32.dll")]
        internal static extern uint GetCurrentProcessId();
    }
}
