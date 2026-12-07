using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CozyPortal.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemeMode
{
    Auto,
    Day,
    Sunset,
    Night
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResolvedTheme
{
    Day,
    Sunset,
    Night
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HotkeyTriggerMode
{
    AltSpace,
    CtrlAlt,
    MiddleMouse,
    XButton1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaskbarMode
{
    Normal,
    AutoHide,
    Hidden
}

public sealed record PinnedAppItem(
    string Id,
    string Title,
    string TargetPath);

public sealed record StickyNoteItem(
    string Id,
    string Text,
    string Color,
    double TiltDeg);

public sealed record BookshelfPlacement(
    int ShelfIndex,
    int OrderIndex);

public sealed record DockWindowOption(
    long Handle,
    string Title,
    string ProcessName);

public sealed record DockWindowPickerPayload(
    string AppId,
    string AppTitle,
    string TargetPath,
    IReadOnlyList<DockWindowOption> Windows);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FileCategory
{
    Document,
    Image,
    Video,
    Audio,
    Archive,
    Note,
    Folder,
    Other
}

public sealed record NormalizedRect(double X, double Y, double Width, double Height)
{
    public bool Contains(double nx, double ny) =>
        nx >= X && nx <= X + Width && ny >= Y && ny <= Y + Height;
}

public sealed class FurnitureZoneConfig
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string HintText { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public bool IsTrash { get; set; }
    public int MaxVisibleItems { get; set; } = 12;
    public NormalizedRect Hitbox { get; set; } = new(0, 0, 0.1, 0.1);
}

public sealed class RoomConfig
{
    public string WorkspaceRoot { get; set; } = string.Empty;
    public ThemeMode ThemeMode { get; set; } = ThemeMode.Day;
    public HotkeyTriggerMode HotkeyMode { get; set; } = HotkeyTriggerMode.AltSpace;
    public TaskbarMode TaskbarMode { get; set; } = TaskbarMode.Normal;
    public bool ReplaceWindowsKey { get; set; } = true;
    public bool ShowAppDock { get; set; } = true;
    public bool ShakeToSummonEnabled { get; set; } = true;
    public bool SoundEnabled { get; set; } = true;
    public bool AmbientRainEnabled { get; set; } = false;
    public bool AutoStartWithWindows { get; set; } = false;
    public string ActiveSkin { get; set; } = "default";
    public string StickyNoteText { get; set; } = "drink water ♡";
    public List<StickyNoteItem> StickyNotes { get; set; } = new();
    public Dictionary<string, BookshelfPlacement> BookshelfLayout { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<PinnedAppItem> PinnedApps { get; set; } = new();
    public List<FurnitureZoneConfig> Zones { get; set; } = new();
}

public sealed record RoomFileItem(
    string FullPath,
    string FileName,
    string DisplayTitle,
    string Extension,
    FileCategory Category,
    long SizeBytes,
    DateTime LastModifiedUtc,
    string SpineColor,
    double TiltDeg,
    double HeightRatio);

public sealed record ZoneSnapshot(
    string ZoneId,
    string DisplayName,
    string HintText,
    string FolderPath,
    bool IsTrash,
    int TotalCount,
    int OverflowCount,
    IReadOnlyList<RoomFileItem> Items);

public sealed record PomodoroState(
    bool IsRunning,
    bool IsBreak,
    int TotalSeconds,
    int RemainingSeconds,
    double Progress);

public sealed class SkinManifest
{
    public string Id { get; set; } = "default";
    public string Name { get; set; } = "Cozy Studio";
    public string Author { get; set; } = "CozyPortal";
    public string? BackgroundImage { get; set; }
    public string? NightOverlayImage { get; set; }
    public string? TrashFrontImage { get; set; }
    public string? AccentDay { get; set; }
    public string? AccentNight { get; set; }
    public Dictionary<string, NormalizedRect>? ZoneHitboxes { get; set; }
}

public sealed record RoomStateSnapshot(
    RoomConfig Config,
    ResolvedTheme ResolvedTheme,
    IReadOnlyList<ZoneSnapshot> Zones,
    PomodoroState Pomodoro,
    bool CanUndo,
    string? LastUndoDescription,
    IReadOnlyList<SkinManifest> Skins);

public sealed record FileMoveEntry(string SourcePath, string DestinationPath);

public sealed record FileActionRecord(
    Guid Id,
    DateTime TimestampUtc,
    string ZoneId,
    string Description,
    IReadOnlyList<FileMoveEntry> Entries);

public sealed record DropResult(
    bool Success,
    string ZoneId,
    string EffectType,
    int ProcessedCount,
    IReadOnlyList<string> FileNames,
    string? ErrorMessage = null);

public sealed record DropFxPayload(
    string ZoneId,
    string EffectType,
    IReadOnlyList<string> FileNames,
    string Origin);

public sealed record SearchEntry(
    string Id,
    string Title,
    string Subtitle,
    string TargetPath,
    string Kind, // "app" | "file" | "zone"
    string? ZoneId = null);
