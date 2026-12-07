using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CozyPortal.Core.Models;

namespace CozyPortal.Core.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _configPath;
    private readonly string _defaultWorkspaceRoot;

    public ConfigService(string? configPath = null, string? defaultWorkspaceRoot = null)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        _configPath = configPath ?? Path.Combine(localAppData, "CozyPortal", "config.json");
        _defaultWorkspaceRoot = defaultWorkspaceRoot ?? Path.Combine(userProfile, "CozyPortal");
    }

    public string ConfigPath => _configPath;

    public RoomConfig LoadOrCreate()
    {
        RoomConfig? config = null;

        if (File.Exists(_configPath))
        {
            try
            {
                var json = File.ReadAllText(_configPath);
                config = JsonSerializer.Deserialize<RoomConfig>(json, JsonOptions);
            }
            catch
            {
                config = null;
            }
        }

        config ??= CreateDefaultConfig();
        EnsureDefaultsAndDirectories(config);
        Save(config);
        return config;
    }

    public void Save(RoomConfig config)
    {
        var dir = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(config, JsonOptions);
        var tempPath = _configPath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _configPath, overwrite: true);
    }

    public RoomConfig CreateDefaultConfig()
    {
        return new RoomConfig
        {
            WorkspaceRoot = _defaultWorkspaceRoot,
            ThemeMode = ThemeMode.Day,
            HotkeyMode = HotkeyTriggerMode.AltSpace,
            ShakeToSummonEnabled = true,
            SoundEnabled = true,
            AmbientRainEnabled = false,
            AutoStartWithWindows = false,
            ActiveSkin = "default",
            StickyNoteText = "drink water ♡",
            StickyNotes = new List<StickyNoteItem>
            {
                new("note-default", "drink water ♡", "#FFF19E", -2.8)
            },
            Zones = new List<FurnitureZoneConfig>
            {
                new()
                {
                    Id = "bookshelf",
                    DisplayName = "Bookshelf",
                    HintText = "drop documents to shelve them",
                    FolderPath = Path.Combine(_defaultWorkspaceRoot, "Bookshelf"),
                    IsTrash = false,
                    MaxVisibleItems = 18,
                    Hitbox = new NormalizedRect(0.03, 0.08, 0.24, 0.72)
                },
                new()
                {
                    Id = "corkboard",
                    DisplayName = "Corkboard",
                    HintText = "drop photos & notes to pin",
                    FolderPath = Path.Combine(_defaultWorkspaceRoot, "Corkboard"),
                    IsTrash = false,
                    MaxVisibleItems = 8,
                    Hitbox = new NormalizedRect(0.55, 0.11, 0.25, 0.31)
                },
                new()
                {
                    Id = "inbox",
                    DisplayName = "Inbox",
                    HintText = "to deal with",
                    FolderPath = Path.Combine(_defaultWorkspaceRoot, "Inbox"),
                    IsTrash = false,
                    MaxVisibleItems = 12,
                    Hitbox = new NormalizedRect(0.56, 0.50, 0.15, 0.14)
                },
                new()
                {
                    Id = "trash",
                    DisplayName = "Trash",
                    HintText = "drop to toss into Recycle Bin",
                    FolderPath = string.Empty,
                    IsTrash = true,
                    MaxVisibleItems = 0,
                    Hitbox = new NormalizedRect(0.60, 0.72, 0.10, 0.19)
                }
            }
        };
    }

    public void EnsureDefaultsAndDirectories(RoomConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.WorkspaceRoot))
        {
            config.WorkspaceRoot = _defaultWorkspaceRoot;
        }

        Directory.CreateDirectory(config.WorkspaceRoot);
        Directory.CreateDirectory(Path.Combine(config.WorkspaceRoot, "custom_skins"));

        // Migrate legacy single stickyNoteText cleanly into StickyNotes list on first run
        if (config.StickyNotes is null)
        {
            config.StickyNotes = new List<StickyNoteItem>();
        }
        if (config.StickyNotes.Count == 0 && !string.IsNullOrWhiteSpace(config.StickyNoteText))
        {
            config.StickyNotes.Add(new StickyNoteItem("note-default", config.StickyNoteText.Trim(), "#FFF19E", -2.8));
        }
        config.BookshelfLayout ??= new Dictionary<string, BookshelfPlacement>(StringComparer.OrdinalIgnoreCase);

        var defaultZones = CreateDefaultConfig().Zones;
        foreach (var def in defaultZones)
        {
            if (config.Zones.All(z => !string.Equals(z.Id, def.Id, StringComparison.OrdinalIgnoreCase)))
            {
                config.Zones.Add(def);
            }
        }

        foreach (var zone in config.Zones)
        {
            if (!zone.IsTrash && !string.IsNullOrWhiteSpace(zone.FolderPath))
            {
                Directory.CreateDirectory(zone.FolderPath);
            }
        }
    }

    public static ResolvedTheme ResolveTheme(ThemeMode mode, DateTime? now = null)
    {
        return mode switch
        {
            ThemeMode.Day => ResolvedTheme.Day,
            ThemeMode.Sunset => ResolvedTheme.Sunset,
            ThemeMode.Night => ResolvedTheme.Night,
            _ => ResolveAutoTheme((now ?? DateTime.Now).Hour)
        };
    }

    private static ResolvedTheme ResolveAutoTheme(int hour)
    {
        if (hour >= 6 && hour < 17) return ResolvedTheme.Day;
        if (hour >= 17 && hour < 20) return ResolvedTheme.Sunset;
        return ResolvedTheme.Night;
    }

    public IReadOnlyList<SkinManifest> DiscoverSkins(RoomConfig config)
    {
        var result = new List<SkinManifest>
        {
            new()
            {
                Id = "default",
                Name = "Cozy Studio (Built-in)",
                Author = "CozyPortal",
                AccentDay = "#D98A5F",
                AccentNight = "#F4B47A"
            }
        };

        var skinsRoot = Path.Combine(config.WorkspaceRoot, "custom_skins");
        if (!Directory.Exists(skinsRoot))
        {
            return result;
        }

        foreach (var dir in Directory.EnumerateDirectories(skinsRoot))
        {
            var manifestPath = Path.Combine(dir, "skin.json");
            if (!File.Exists(manifestPath)) continue;

            try
            {
                var manifest = JsonSerializer.Deserialize<SkinManifest>(File.ReadAllText(manifestPath), JsonOptions);
                if (manifest != null)
                {
                    manifest.Id = string.IsNullOrWhiteSpace(manifest.Id) ? Path.GetFileName(dir) : manifest.Id;
                    if (string.IsNullOrWhiteSpace(manifest.Name))
                    {
                        manifest.Name = manifest.Id;
                    }
                    result.Add(manifest);
                }
            }
            catch
            {
                // Ignore malformed custom skins cleanly
            }
        }

        return result;
    }
}
