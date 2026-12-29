namespace Pezhvak.Core.Models;

/// <summary>A keyboard layout installed on Windows, identified by its real HKL handle.</summary>
public sealed class KeyboardLayoutInfo
{
    public KeyboardLayoutInfo(uint hkl, uint lcid, string displayName)
    {
        Hkl = hkl;
        Lcid = lcid;
        DisplayName = displayName;
    }

    /// <summary>Handle to Keyboard Layout (HKL), exactly as returned by Windows.</summary>
    public uint Hkl { get; }

    /// <summary>Language ID embedded in the low word of the HKL.</summary>
    public uint Lcid { get; }

    public string DisplayName { get; }

    public bool IsPersian => Lcid == 0x0429;

    public string HklText => $"0x{Hkl:X8}";

    public override string ToString() => $"{DisplayName} ({HklText})";
}

public enum SoundTarget
{
    None = 0,
    Persian = 1,
    English = 2
}

public enum LayoutAssignment
{
    None = 0,
    Persian = 1,
    English = 2
}

public enum SoundId
{
    Persian = 1,
    English = 2,
    Default3 = 3,
    Default4 = 4,
    Correct = 5,
    Copy = 6,
    Paste = 7,
    Drop = 8,
    Crystal = 9,
    Breeze = 10,
    Orbit = 11,
    Wood = 12,
    Spark = 13
}