using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KhaiUSAGE.Collector;
using Microsoft.Win32;

namespace KhaiUSAGE.App.Services;

public enum IntegrationState { NotConnected, Connected, ConnectedElsewhere, OtherStatusLine, Invalid }

public sealed record IntegrationResult(bool Success, string Message, string? BackupPath);

public enum CommandForm { Bare, Quoted, Unsupported }

/// <summary>
/// Adds/removes KhaiUSAGE's <c>statusLine</c> entry in Claude Code's user settings.json.
/// Safety rules: only the <c>statusLine</c> key is ever added, replaced or removed; every other key keeps its
/// value and order; the original file is backed up first; the write is atomic and aborted if the file changed
/// while we were working. Output reproduces Claude Code's own JSON.stringify(obj, null, 2) formatting so that
/// Connect followed by Disconnect restores the original bytes for files Claude Code wrote.
/// </summary>
public sealed class ClaudeIntegration(string settingsPath, string collectorExePath, string backupDirectory)
{
    private const string StatusLineKey = "statusLine";
    private const string CollectorFileName = "KhaiUSAGE.Collector.exe";
    private const string ManagedSettingsDirectory = @"C:\Program Files\ClaudeCode";
    private const string PolicyKey = @"SOFTWARE\Policies\ClaudeCode";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    private static readonly JsonDocumentOptions StrictJson = new()
    {
        AllowDuplicateProperties = false,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    /// <summary>Test hook: runs after the temp file is written, right before the "file changed?" check.</summary>
    internal Action? BeforeCommitForTest { get; set; }

    public static string DefaultSettingsPath()
    {
        var configDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (!string.IsNullOrWhiteSpace(configDir)) return Path.Combine(configDir, "settings.json");
        var profile = Environment.GetEnvironmentVariable("USERPROFILE");
        if (string.IsNullOrWhiteSpace(profile)) profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(profile, ".claude", "settings.json");
    }

    public const string QuotedPathWarning =
        "Install path contains spaces or special characters; this works only when Claude Code uses Git Bash. " +
        @"Install to a path without spaces (the default %LOCALAPPDATA%\Programs\KhaiUSAGE is fine).";

    public const string UnsupportedPathMessage =
        "The install path contains $, ` or \", which cannot be quoted safely in a Claude Code status line command. " +
        @"KhaiUSAGE did not change Claude Code settings; install to a path without them (the default %LOCALAPPDATA%\Programs\KhaiUSAGE is fine).";

    /// <summary>
    /// How the Collector path is written into <c>statusLine.command</c>. Claude Code on Windows runs the command
    /// with Git Bash when available, otherwise with PowerShell. A bare path runs in both; in PowerShell a lone
    /// double-quoted string is only an expression (the path is printed, the Collector never runs). So the bare form
    /// is used whenever the path holds only characters that mean nothing to either shell; otherwise the quoted
    /// form (works in Git Bash only); paths with <c>$</c>, a backtick or <c>"</c> cannot be quoted safely at all.
    /// </summary>
    public static CommandForm FormFor(string exePath)
    {
        if (exePath.AsSpan().IndexOfAny("$`\"") >= 0) return CommandForm.Unsupported;
        foreach (var c in exePath)
        {
            if (!(char.IsLetterOrDigit(c) || c is '\\' or '/' or ':' or '.' or '_' or '-')) return CommandForm.Quoted;
        }
        return CommandForm.Bare;
    }

    /// <summary>Null for a bare-safe path; the Git Bash-only warning for a quoted one; the refusal for an unquotable one.</summary>
    public static string? InstallPathNote(string exePath) => FormFor(exePath) switch
    {
        CommandForm.Quoted => QuotedPathWarning,
        CommandForm.Unsupported => UnsupportedPathMessage,
        _ => null,
    };

    /// <summary>
    /// <c>C:\x\KhaiUSAGE.Collector.exe</c> → <c>C:/x/KhaiUSAGE.Collector.exe</c> (bare);
    /// <c>C:\Program Files\x\KhaiUSAGE.Collector.exe</c> → <c>"C:/Program Files/x/KhaiUSAGE.Collector.exe"</c>.
    /// Throws <see cref="ArgumentException"/> for a path that cannot be quoted safely (see <see cref="FormFor"/>).
    /// </summary>
    public static string BuildCommand(string exePath)
    {
        var path = exePath.Replace('\\', '/');
        return FormFor(exePath) switch
        {
            CommandForm.Bare => path,
            CommandForm.Quoted => "\"" + path + "\"",
            _ => throw new ArgumentException(UnsupportedPathMessage, nameof(exePath)),
        };
    }

    /// <summary>The Git Bash-only warning when this copy's Collector path needs the quoted form, else null.</summary>
    public string? PathNote => InstallPathNote(collectorExePath);

    public IntegrationState GetState()
    {
        try
        {
            return Load().State;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return IntegrationState.Invalid;
        }
    }

    public IntegrationResult Connect(DateTimeOffset nowLocal)
    {
        var form = FormFor(collectorExePath);
        if (form == CommandForm.Unsupported) return new IntegrationResult(false, UnsupportedPathMessage, null);
        var warning = form == CommandForm.Quoted ? Environment.NewLine + QuotedPathWarning : "";

        if (IsLink(settingsPath)) return LinkResult();
        Snapshot snap;
        try { snap = Load(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ReadFailed(e); }

        switch (snap.State)
        {
            case IntegrationState.Connected:
                return new IntegrationResult(true, "Already connected to Claude Code." + warning, null);
            case IntegrationState.OtherStatusLine:
                return new IntegrationResult(false,
                    "Claude Code already has a status line from another tool. KhaiUSAGE did not change it; remove it first if you want to use KhaiUSAGE.", null);
            case IntegrationState.Invalid:
                return InvalidResult();
        }

        var root = snap.Root ?? new JsonObject();
        // Replacing an existing key keeps its position; a new key is appended at the end.
        root[StatusLineKey] = new JsonObject
        {
            ["type"] = "command",
            ["command"] = BuildCommand(collectorExePath),
        };
        return Commit(snap, root, nowLocal, "Connected to Claude Code. The status line appears after Claude Code's next response." + warning);
    }

    public IntegrationResult Disconnect(DateTimeOffset nowLocal)
    {
        if (IsLink(settingsPath)) return LinkResult();
        Snapshot snap;
        try { snap = Load(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ReadFailed(e); }

        switch (snap.State)
        {
            case IntegrationState.NotConnected:
                return new IntegrationResult(true, "Not connected; nothing to remove.", null);
            case IntegrationState.OtherStatusLine:
                return new IntegrationResult(false,
                    "The status line in Claude Code belongs to another tool. KhaiUSAGE did not change it.", null);
            case IntegrationState.Invalid:
                return InvalidResult();
        }

        var root = snap.Root!;
        root.Remove(StatusLineKey);
        return Commit(snap, root, nowLocal, "Disconnected from Claude Code.");
    }

    /// <summary>Non-null when a managed (organization) policy could block or override the mod or the status line.</summary>
    public static string? ManagedPolicyWarning(string? managedSettingsJson) =>
        ManagedPolicyWarning(managedSettingsJson is null ? [] : [managedSettingsJson]);

    /// <summary>
    /// Non-null when ANY managed source sets <c>statusLine</c>, <c>disableAllHooks: true</c> or
    /// <c>allowManagedHooksOnly: true</c>, or when a source cannot be parsed (policy cannot be verified).
    /// Blank sources are ignored. Never throws.
    /// </summary>
    public static string? ManagedPolicyWarning(IEnumerable<string> managedSettingsJsonSources)
    {
        var reasons = new List<string>();
        var managedStatusLine = false;
        var unreadable = false;
        foreach (var source in managedSettingsJsonSources)
        {
            if (string.IsNullOrWhiteSpace(source)) continue;
            try
            {
                if (JsonNode.Parse(source, nodeOptions: null, StrictJson) is not JsonObject root)
                {
                    unreadable = true;
                    continue;
                }
                if (root.ContainsKey(StatusLineKey)) managedStatusLine = true;
                if (IsTrue(root, "disableAllHooks")) reasons.Add("disableAllHooks is on");
                if (IsTrue(root, "allowManagedHooksOnly")) reasons.Add("allowManagedHooksOnly is on");
                if (IsManagedModsOnly(root)) reasons.Add("allowManagedModsOnly is on");
            }
            catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or FormatException)
            {
                unreadable = true;
            }
        }

        var parts = new List<string>();
        if (reasons.Count > 0)
            parts.Add("Your organization's Claude Code policy may block the KhaiUSAGE mod (" +
                      string.Join(", ", reasons.Distinct()) + ").");
        if (managedStatusLine)
            parts.Add("Your organization's policy sets its own statusLine, which only affects the legacy KhaiUSAGE status line, not the mod.");
        if (parts.Count > 0) return string.Join(" ", parts);
        return unreadable
            ? "Your organization's Claude Code managed settings could not be read, so KhaiUSAGE cannot verify that policy allows its mod or status line."
            : null;
    }

    /// <summary>
    /// Reads every Claude Code managed-settings source (read-only, never throws): <c>managed-settings.json</c>,
    /// each <c>managed-settings.d\*.json</c> (file-name order), then the HKLM and HKCU
    /// <c>SOFTWARE\Policies\ClaudeCode</c> value <c>Settings</c>. Unreadable sources are skipped.
    /// </summary>
    public static IReadOnlyList<string> ReadManagedSettingsSources() =>
        ReadManagedSettingsSources(ManagedSettingsDirectory, includeRegistry: true);

    /// <summary>Test seam: a different base directory, and the registry can be skipped.</summary>
    internal static IReadOnlyList<string> ReadManagedSettingsSources(string directory, bool includeRegistry)
    {
        var sources = new List<string>();
        try
        {
            var files = new List<string> { Path.Combine(directory, "managed-settings.json") };
            var dropInDir = Path.Combine(directory, "managed-settings.d");
            if (Directory.Exists(dropInDir))
                files.AddRange(Directory.GetFiles(dropInDir, "*.json").Order(StringComparer.OrdinalIgnoreCase));
            foreach (var file in files)
            {
                try
                {
                    if (File.Exists(file)) sources.Add(File.ReadAllText(file));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }

        if (!includeRegistry) return sources;
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using var key = hive.OpenSubKey(PolicyKey, writable: false);
                if (key?.GetValue("Settings") is string s && !string.IsNullOrWhiteSpace(s)) sources.Add(s);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return sources;
    }

    /// <summary>
    /// True when the settings path is a symbolic link, junction or other reparse point. Replacing it atomically
    /// would swap the link itself for a regular file, so such files are refused. (Hard links cannot be told
    /// apart cheaply; an atomic replace detaches this name from the other hard-linked names.)
    /// </summary>
    private static bool IsLink(string path)
    {
        try
        {
            if (new FileInfo(path).LinkTarget is not null) return true;
            return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false; // missing (FileNotFound/DirectoryNotFound are IOExceptions) or unreadable: Load reports it
        }
    }

    private static IntegrationResult LinkResult() =>
        new(false, "Claude Code settings.json is a link (symbolic link or junction); KhaiUSAGE did not change it. Add the statusLine manually.", null);

    /// <summary><c>pluginConfigs."cc-plugin-sec-default@builtin".options.allowManagedModsOnly: true</c> (stops user-installed mods).</summary>
    private static bool IsManagedModsOnly(JsonObject root) =>
        root["pluginConfigs"] is JsonObject configs
        && configs["cc-plugin-sec-default@builtin"] is JsonObject plugin
        && plugin["options"] is JsonObject options
        && IsTrue(options, "allowManagedModsOnly");

    private static bool IsTrue(JsonObject o, string key) =>
        o.TryGetPropertyValue(key, out var v) && v is JsonValue && v.GetValueKind() == JsonValueKind.True;

    // ---------------------------------------------------------------- load / classify

    /// <summary>The file as read: raw bytes (null = missing), parsed root and formatting to reproduce.</summary>
    private sealed record Snapshot(byte[]? Bytes, JsonObject? Root, IntegrationState State, TextStyle Style);

    /// <summary>Bytes surrounding the JSON value: BOM, leading/trailing whitespace and the newline style.</summary>
    private sealed record TextStyle(bool Bom, string Leading, string Trailing, string NewLine)
    {
        public static readonly TextStyle Default = new(false, "", "\n", "\n");
    }

    private Snapshot Load()
    {
        var bytes = ReadBytes(settingsPath);
        if (bytes is null) return new Snapshot(null, null, IntegrationState.NotConnected, TextStyle.Default);

        var bom = bytes.AsSpan().StartsWith(Utf8Bom);
        string text;
        try { text = StrictUtf8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)); }
        catch (DecoderFallbackException) { return Invalid(bytes); }

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(text, nodeOptions: null, StrictJson) as JsonObject;
            // Materialize every node now so problems surface here, not halfway through a write.
            if (root is not null) _ = Serialize(root, "\n");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            return Invalid(bytes);
        }
        if (root is null) return Invalid(bytes);

        var start = 0;
        while (start < text.Length && IsJsonWhitespace(text[start])) start++;
        var end = text.Length;
        while (end > start && IsJsonWhitespace(text[end - 1])) end--;
        var style = new TextStyle(bom, text[..start], text[end..], text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n");

        return new Snapshot(bytes, root, Classify(root), style);
    }

    private static Snapshot Invalid(byte[] bytes) => new(bytes, null, IntegrationState.Invalid, TextStyle.Default);

    private static bool IsJsonWhitespace(char c) => c is ' ' or '\t' or '\r' or '\n';

    private IntegrationState Classify(JsonObject root)
    {
        if (!root.TryGetPropertyValue(StatusLineKey, out var statusLine)) return IntegrationState.NotConnected;
        if (statusLine is not JsonObject sl
            || !sl.TryGetPropertyValue("command", out var commandNode)
            || commandNode is not JsonValue commandValue
            || commandValue.GetValueKind() != JsonValueKind.String)
        {
            return IntegrationState.OtherStatusLine;
        }

        var command = commandValue.GetValue<string>();
        var isCommandType = sl.TryGetPropertyValue("type", out var type)
                            && type is JsonValue tv && tv.GetValueKind() == JsonValueKind.String
                            && tv.GetValue<string>() == "command";
        if (!TryGetSingleCollectorPath(command, out var path)) return IntegrationState.OtherStatusLine;
        // Both the bare and the double-quoted form of this copy's Collector count as connected.
        return isCommandType && string.Equals(path, collectorExePath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)
            ? IntegrationState.Connected
            : IntegrationState.ConnectedElsewhere;
    }

    /// <summary>
    /// True only when the whole command is a single path to <c>KhaiUSAGE.Collector.exe</c>, bare or wrapped in
    /// double quotes, with no arguments, operators or shell expansions; <paramref name="path"/> is that path
    /// without the quotes. Composite commands that merely mention the Collector belong to the user and must not
    /// be rewritten or removed.
    /// </summary>
    private static bool TryGetSingleCollectorPath(string command, out string path)
    {
        path = command.Trim();
        if (path.Length >= 2 && path[0] == '"' && path[^1] == '"')
        {
            path = path[1..^1];
            if (path.AsSpan().IndexOfAny("\"$`") >= 0) return false;
        }
        else if (path.AsSpan().IndexOfAny(" \t\r\n\"'&|;<>()$`*?") >= 0)
        {
            return false;
        }

        var name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        return string.Equals(name, CollectorFileName, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[]? ReadBytes(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    // ---------------------------------------------------------------- write

    private IntegrationResult Commit(Snapshot snap, JsonObject root, DateTimeOffset nowLocal, string successMessage)
    {
        var style = snap.Style;
        var body = Serialize(root, style.NewLine);
        var text = style.Leading + body + style.Trailing;
        var output = style.Bom ? [.. Utf8Bom, .. StrictUtf8.GetBytes(text)] : StrictUtf8.GetBytes(text);

        string? backupPath = null;
        if (snap.Bytes is not null)
        {
            try { backupPath = WriteBackup(snap.Bytes, nowLocal); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new IntegrationResult(false,
                    "Could not back up Claude Code settings (" + e.Message + "). Nothing was changed.", null);
            }
        }

        bool committed;
        try
        {
            committed = AtomicFile.Write(settingsPath, stream => stream.Write(output), () =>
            {
                BeforeCommitForTest?.Invoke();
                if (IsLink(settingsPath)) return false;
                var current = ReadBytes(settingsPath);
                return snap.Bytes is null ? current is null : current is not null && current.AsSpan().SequenceEqual(snap.Bytes);
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new IntegrationResult(false,
                "Could not write Claude Code settings (" + e.Message + "). The original file was left as it was.", backupPath);
        }

        return committed
            ? new IntegrationResult(true, successMessage, backupPath)
            : new IntegrationResult(false,
                "Claude Code settings changed while KhaiUSAGE was updating them. Nothing was changed; please try again.", backupPath);
    }

    private string WriteBackup(byte[] bytes, DateTimeOffset nowLocal)
    {
        Directory.CreateDirectory(backupDirectory);
        var stem = "claude-settings." + nowLocal.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        for (var n = 0; ; n++)
        {
            if (n > 1000) throw new IOException("Too many backups with the same timestamp.");
            var path = Path.Combine(backupDirectory, n == 0 ? stem + ".json" : stem + "-" + n.ToString(CultureInfo.InvariantCulture) + ".json");
            if (File.Exists(path)) continue;
            try
            {
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
                return path;
            }
            catch (IOException) when (File.Exists(path) && n < 1000)
            {
                // Lost a race for this name; try the next suffix.
            }
        }
    }

    private static IntegrationResult ReadFailed(Exception e) =>
        new(false, "Could not read Claude Code settings (" + e.Message + "). Nothing was changed.", null);

    private static IntegrationResult InvalidResult() =>
        new(false, "Claude Code settings.json is not a valid JSON object. KhaiUSAGE did not change it; fix the file first.", null);

    // ---------------------------------------------------------------- JSON.stringify(value, null, 2)

    internal static string Serialize(JsonNode? node, string newLine)
    {
        var sb = new StringBuilder();
        WriteNode(sb, node, 0, newLine);
        return sb.ToString();
    }

    private static void WriteNode(StringBuilder sb, JsonNode? node, int depth, string newLine)
    {
        switch (node)
        {
            case null:
                sb.Append("null");
                break;
            case JsonObject obj:
                if (obj.Count == 0) { sb.Append("{}"); break; }
                sb.Append('{');
                var firstProperty = true;
                foreach (var (name, value) in obj)
                {
                    if (!firstProperty) sb.Append(',');
                    firstProperty = false;
                    sb.Append(newLine).Append(' ', (depth + 1) * 2);
                    WriteString(sb, name);
                    sb.Append(": ");
                    WriteNode(sb, value, depth + 1, newLine);
                }
                sb.Append(newLine).Append(' ', depth * 2).Append('}');
                break;
            case JsonArray arr:
                if (arr.Count == 0) { sb.Append("[]"); break; }
                sb.Append('[');
                for (var i = 0; i < arr.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(newLine).Append(' ', (depth + 1) * 2);
                    WriteNode(sb, arr[i], depth + 1, newLine);
                }
                sb.Append(newLine).Append(' ', depth * 2).Append(']');
                break;
            default:
                switch (node.GetValueKind())
                {
                    case JsonValueKind.String:
                        WriteString(sb, node.GetValue<string>());
                        break;
                    case JsonValueKind.Number:
                        // Parsed numbers keep their original text.
                        sb.Append(node.ToJsonString());
                        break;
                    case JsonValueKind.True:
                        sb.Append("true");
                        break;
                    case JsonValueKind.False:
                        sb.Append("false");
                        break;
                    case JsonValueKind.Null:
                        sb.Append("null");
                        break;
                    default:
                        throw new InvalidOperationException("Unsupported JSON value kind " + node.GetValueKind() + ".");
                }
                break;
        }
    }

    /// <summary>String escaping exactly as JSON.stringify (ES2019+): minimal escapes, everything else raw.</summary>
    private static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        AppendUnicodeEscape(sb, c);
                    }
                    else if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                    {
                        sb.Append(c).Append(s[i + 1]);
                        i++;
                    }
                    else if (char.IsSurrogate(c))
                    {
                        AppendUnicodeEscape(sb, c); // lone surrogate
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }
        sb.Append('"');
    }

    private static void AppendUnicodeEscape(StringBuilder sb, char c) =>
        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
}
