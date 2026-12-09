using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace KhaiUSAGE.App.Shell;

/// <summary>
/// Appends unexpected exceptions to <c>&lt;data directory&gt;\crash.log</c> so a crash in a Release build leaves a
/// trace. An entry holds only the UTC time, app version, context and the exception (type, message, stack trace);
/// never payload data or file contents. The file stays within <see cref="MaxBytes"/>: when an entry would push it
/// over, the file is moved to <c>crash.log.1</c> (replacing the previous one) and a new file is started.
/// Never throws.
/// </summary>
public static class CrashLog
{
    public const string FileName = "crash.log";
    public const long MaxBytes = 256 * 1024;

    /// <summary>Longest entry written, in characters; leaves room for the header within <see cref="MaxBytes"/>.</summary>
    private const int MaxEntryChars = 64 * 1024;

    private static readonly object Gate = new();
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string AppVersion { get; } = ReadVersion();

    /// <summary>Appends one entry. Any failure (unusable directory, locked file, invalid path) is swallowed.</summary>
    public static void Write(string directory, Exception exception, string context, DateTimeOffset nowUtc)
    {
        try
        {
            var detail = exception.ToString();
            if (detail.Length > MaxEntryChars) detail = detail[..MaxEntryChars] + Environment.NewLine + "[truncated]";
            var entry = string.Create(CultureInfo.InvariantCulture,
                $"[{nowUtc.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ}] KhaiUSAGE {AppVersion} ({context}){Environment.NewLine}{detail}{Environment.NewLine}{Environment.NewLine}");
            var bytes = Utf8NoBom.GetBytes(entry);

            lock (Gate)
            {
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, FileName);
                var existing = new FileInfo(path);
                if (existing.Exists && existing.Length + bytes.Length > MaxBytes)
                    File.Move(path, path + ".1", overwrite: true);

                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                stream.Write(bytes);
            }
        }
        catch (Exception)
        {
            // Logging must never turn into a second crash.
        }
    }

    private static string ReadVersion()
    {
        try
        {
            var assembly = typeof(CrashLog).Assembly;
            return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                   ?? assembly.GetName().Version?.ToString()
                   ?? "unknown";
        }
        catch (Exception)
        {
            return "unknown";
        }
    }
}
