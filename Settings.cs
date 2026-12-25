using System.Text.Json;

namespace SE2GridLink;

/// <summary>In the order of the page on the hologram.</summary>
internal enum Setting { Key, Size, Brightness, Finger, Sounds }

/// <summary>
/// What the player sets on the hologram. In percent of the values in <see cref="WristTuning"/>: 100 = as GridLink was made. Key: the game's name,
/// null = the default.
/// </summary>
internal sealed record WristSettings
{
    public const int Count = 5;

    /// <summary>100 is in the middle of each.</summary>
    public readonly record struct Range(int Low, int High, int Step);

    public string? Key { get; init; }
    public int Size { get; init; } = 100;
    public int Brightness { get; init; } = 100;
    public int Finger { get; init; } = 100;
    public int Sounds { get; init; } = 100;

    public bool Changed => this != new WristSettings();

    public static string NameOf(Setting s) => s switch
    {
        Setting.Key => "Key to raise the arm",
        Setting.Size => "Hologram size",
        Setting.Brightness => "Brightness",
        Setting.Finger => "Finger speed",
        _ => "Sounds",
    };

    public static Range RangeOf(Setting s) => s switch
    {
        Setting.Size => new(70, 130, 5),
        Setting.Sounds => new(0, 200, 10),
        _ => new(40, 160, 10),
    };

    public int Of(Setting s) => s switch { Setting.Size => Size, Setting.Brightness => Brightness, Setting.Finger => Finger, Setting.Sounds => Sounds, _ => 100 };

    /// <summary>Brought to the nearest step of its range.</summary>
    public WristSettings With(Setting s, float value)
    {
        var (low, high, step) = RangeOf(s);
        int v = low + (int)MathF.Round((Math.Clamp(value, low, high) - low) / step) * step;
        return s switch
        {
            Setting.Size => this with { Size = v },
            Setting.Brightness => this with { Brightness = v },
            Setting.Finger => this with { Finger = v },
            Setting.Sounds => this with { Sounds = v },
            _ => this,
        };
    }

    /// <summary>place: 0 = left end of the slider, 1 = right end.</summary>
    public WristSettings Slide(Setting s, float place) => RangeOf(s) is var r ? With(s, r.Low + place * (r.High - r.Low)) : this;

    public WristSettings Turn(Setting s, int steps) => With(s, Of(s) + steps * RangeOf(s).Step);

    public float PlaceOf(Setting s) => RangeOf(s) is var r ? (float)(Of(s) - r.Low) / (r.High - r.Low) : 0;

    /// <summary>The same arrays, so that two results can be compared. The limits are those of <see cref="WristTuning.Parse"/>.</summary>
    public WristTuning Apply(WristTuning t) => t with
    {
        HologramSize = Math.Clamp(t.HologramSize * Size / 100, .5f, 2),
        HologramBrightness = Math.Min(t.HologramBrightness * Brightness / 100, 100),
        HologramBeam = Math.Min(t.HologramBeam * Brightness / 100, 100),
        PointerSpeed = Math.Min(t.PointerSpeed * Finger / 100, 10),
        SoundVolume = Math.Min(t.SoundVolume * Sounds / 100, 2),
    };

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true, IgnoreReadOnlyProperties = true });

    /// <summary>Throws when it is no JSON; values out of range are brought into it.</summary>
    public static WristSettings Parse(string json)
    {
        var s = JsonSerializer.Deserialize<WristSettings>(json, new JsonSerializerOptions { AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip }) ?? new();
        foreach (var each in new[] { Setting.Size, Setting.Brightness, Setting.Finger, Setting.Sounds })
            s = s.With(each, s.Of(each));
        return string.IsNullOrWhiteSpace(s.Key) ? s with { Key = null } : s;
    }

    /// <summary>For the player: "Keyboard::NumpadSubtract" is "Numpad −".</summary>
    public static string KeyLabel(string name)
    {
        string key = name[(name.LastIndexOf(':') + 1)..];
        if (name.StartsWith("Mouse::", StringComparison.Ordinal))
            return key + " mouse";
        if (key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1]))
            return key[1..];
        if (key.StartsWith("Numpad", StringComparison.Ordinal))
            return "Numpad " + key[6..] switch { "Subtract" => "−", "Add" => "+", "Multiply" => "×", "Divide" => "/", "Decimal" => ",", var k => k };
        return key switch
        {
            "Back" => "Backspace",
            "Capital" => "Caps Lock",
            "PageUp" => "Page Up",
            "PageDown" => "Page Down",
            "OemComma" => ",",
            "OemPeriod" => ".",
            "OemMinus" => "-",
            "OemEquals" => "=",
            "OemSemicolon" => ";",
            "OemForwardSlash" => "/",
            "OemBackSlash" => "\\",
            "OemOpenBrackets" => "[",
            "OemCloseBrackets" => "]",
            "OemBacktick" => "`",
            "OemQuotes" => "'",
            _ => key.StartsWith("Oem", StringComparison.Ordinal) ? "Key " + key[3..] : key,
        };
    }

    /// <summary>May the arm be raised with it? Not with keys that only go together with others, that leave the page, or that belong to Windows.</summary>
    public static bool KeyAllowed(string name) => name.StartsWith("Keyboard::", StringComparison.Ordinal) &&
        name[10..] is not ("Escape" or "Shift" or "Control" or "Alt" or "LWin" or "RWin" or "Apps" or "Sleep" or "NumLock" or "ScrollLock" or "PrintScreen")
        && !name[10..].StartsWith("Volume", StringComparison.Ordinal) && !name[10..].StartsWith("Media", StringComparison.Ordinal)
        && !name[10..].StartsWith("Browser", StringComparison.Ordinal) && !name[10..].StartsWith("Launch", StringComparison.Ordinal);
}

/// <summary>The settings in a file of the player's own folder, so that a new version of GridLink finds them again.</summary>
internal sealed class SettingsFile(string path)
{
    /// <summary>problem: null when it was read or does not exist yet.</summary>
    public WristSettings Load(out string? problem)
    {
        problem = null;
        try
        {
            return File.Exists(path) ? WristSettings.Parse(File.ReadAllText(path)) : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            problem = ex.Message;
            return new();
        }
    }

    /// <summary>Null when it worked. A crash in between leaves the old file.</summary>
    public string? Save(WristSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".new", settings.ToJson());
            File.Move(path + ".new", path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }
}

/// <summary>What the page shows. Pointed: the row under the finger, -1 = none. Asking: waits for the new key.</summary>
internal sealed record SettingsView(WristSettings Values, string Key, int Pointed, bool Asking);
