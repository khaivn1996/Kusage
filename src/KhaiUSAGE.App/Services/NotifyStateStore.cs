using System.IO;
using KhaiUSAGE.Collector;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KhaiUSAGE.App.Services;

internal sealed record NotifyStateDto(int SchemaVersion, List<string>? SentKeys);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(NotifyStateDto))]
internal sealed partial class NotifyStateJsonContext : JsonSerializerContext;

/// <summary>Persists sent-alert keys in notify-state.json with atomic writes.</summary>
public sealed class NotifyStateStore(string directory)
{
    public const string FileName = "notify-state.json";
    private const int CurrentSchemaVersion = 1;

    public string FilePath => Path.Combine(directory, FileName);

    public NotifyState Load()
    {
        try
        {
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var dto = JsonSerializer.Deserialize(stream, NotifyStateJsonContext.Default.NotifyStateDto);
            if (dto is null || dto.SchemaVersion != CurrentSchemaVersion || dto.SentKeys is null)
                return NotifyState.Empty;
            return new NotifyState(new HashSet<string>(dto.SentKeys.Where(k => k is not null)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return NotifyState.Empty;
        }
    }

    public void Save(NotifyState s)
    {
        var dto = new NotifyStateDto(CurrentSchemaVersion, s.SentKeys.Order(StringComparer.Ordinal).ToList());
        AtomicFile.Write(FilePath, stream =>
            JsonSerializer.Serialize(stream, dto, NotifyStateJsonContext.Default.NotifyStateDto));
    }

    public void Delete()
    {
        try { File.Delete(FilePath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
