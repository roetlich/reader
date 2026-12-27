using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pace.Core;

public enum ControlSide { Left, Right }
public enum ReaderFont { Inter, Lexend, OpenDyslexic }

public sealed record ReaderSettings(
    int WordsPerMinute = 200,
    ControlSide LandscapeControls = ControlSide.Right,
    bool HoldToRead = true,
    bool AdaptiveTiming = true,
    bool HighlightFocus = true,
    bool Definitions = true,
    bool MotionCues = false,
    ReaderFont Font = ReaderFont.Inter,
    int WordScale = 100,
    int SentenceScale = 100,
    bool WideSpacing = false,
    bool DarkTheme = false,
    bool SeamlessReading = true,
    bool AnalogSpeed = true,
    bool ShortPhrases = false)
{
    public const int MinSpeed = 75;
    public const int MaxSpeed = 750;
    public const int SpeedStep = 25;
    public const int MinScale = 80;
    public const int MaxScale = 150;
    public const int MaxDesktopWordScale = 300;

    public ReaderSettings Validated() => this with
    {
        // Bring older 10-WPM settings onto the same grid as the slider and buttons.
        WordsPerMinute = (Math.Clamp(WordsPerMinute, MinSpeed, MaxSpeed) + SpeedStep / 2) / SpeedStep * SpeedStep,
        LandscapeControls = Enum.IsDefined(LandscapeControls) ? LandscapeControls : ControlSide.Right,
        Font = Enum.IsDefined(Font) ? Font : ReaderFont.Inter,
        WordScale = Math.Clamp(WordScale, MinScale, MaxDesktopWordScale),
        SentenceScale = Math.Clamp(SentenceScale, MinScale, MaxScale)
    };
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true, WriteIndented = true, AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ReaderSettings))]
internal partial class SettingsJson : JsonSerializerContext;

public abstract class SettingsStore
{
    protected abstract string? Read();
    protected abstract void Write(string json);

    public ReaderSettings Load()
    {
        try
        {
            var json = Read();
            if (json is not null)
                return JsonSerializer.Deserialize(json, SettingsJson.Default.ReaderSettings)?.Validated() ?? new();

            // Create an editable example on first launch, but don't overwrite a malformed file.
            Save(new());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public bool Save(ReaderSettings settings)
    {
        try
        {
            Write(JsonSerializer.Serialize(settings.Validated(), SettingsJson.Default.ReaderSettings));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

public sealed class FileSettingsStore(string directory) : SettingsStore
{
    private readonly string _path = Path.Combine(directory, "settings.json");

    public static FileSettingsStore ForDesktop()
    {
        var root = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrEmpty(root) || !Path.IsPathRooted(root))
            root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrEmpty(root))
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return new(Path.Combine(root, "pace"));
    }

    protected override string? Read() => File.Exists(_path) ? File.ReadAllText(_path) : null;

    protected override void Write(string json)
    {
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temp, json + Environment.NewLine);
            File.Move(temp, _path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
