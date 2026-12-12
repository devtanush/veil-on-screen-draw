using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;

namespace Veil;

internal enum Corner { TopLeft, TopRight, BottomLeft, BottomRight }

internal readonly record struct Shortcut(uint Modifiers, uint VirtualKey)
{
    public static Shortcut Default => new(6, 0x44);

    [JsonIgnore]
    public bool IsValid => Modifiers is >= 1 and <= 7
        && (Modifiers & 3) != 0
        && (VirtualKey is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x70 and <= 0x87)
        && VirtualKey != 0x7B
        && !(VirtualKey == 0x73 && Modifiers == 1)
        && !(VirtualKey == 0x5A && Modifiers is 2 or 6);

    public override string ToString()
    {
        var keys = new List<string>();
        if ((Modifiers & 2) != 0) keys.Add("Ctrl");
        if ((Modifiers & 1) != 0) keys.Add("Alt");
        if ((Modifiers & 4) != 0) keys.Add("Shift");
        keys.Add(VirtualKey is >= 0x30 and <= 0x5A
            ? ((char)VirtualKey).ToString()
            : KeyInterop.KeyFromVirtualKey((int)VirtualKey).ToString());
        return string.Join(" + ", keys);
    }
}

internal sealed class Preferences
{
    private static readonly string DirectoryPath = Environment.GetEnvironmentVariable("VEIL_DATA_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Veil");
    private static readonly string FilePath = Path.Combine(DirectoryPath, "settings.json");

    public Corner Corner { get; set; } = Corner.BottomRight;
    public Shortcut Shortcut { get; set; } = Shortcut.Default;
    public int? ToolbarX { get; set; }
    public int? ToolbarY { get; set; }
    public int PenColor { get; set; }
    public int PenWidth { get; set; } = 4;
    public bool StartupPromptShown { get; set; }

    public static Preferences Load()
    {
        try
        {
            var prefs = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath));
            if (prefs is null) return new Preferences();
            if (!Enum.IsDefined(prefs.Corner)) prefs.Corner = Corner.BottomRight;
            if (!prefs.Shortcut.IsValid) prefs.Shortcut = Shortcut.Default;
            prefs.PenColor = Math.Clamp(prefs.PenColor, 0, Ui.Inks.Length - 1);
            prefs.PenWidth = Math.Clamp(prefs.PenWidth, 1, 12);
            return prefs;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Preferences();
        }
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var pending = FilePath + ".tmp";
            File.WriteAllText(pending, JsonSerializer.Serialize(this));
            File.Move(pending, FilePath, overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
