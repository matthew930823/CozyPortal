using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CozyPortal.Core.Models;

namespace CozyPortal.Core.Services;

public sealed class AppSearchService
{
    private readonly List<SearchEntry> _appEntries = new();
    private readonly object _lock = new();

    public void RebuildAppIndex(IEnumerable<string>? customRoots = null)
    {
        var roots = customRoots?.ToList() ?? new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        };

        var discovered = new Dictionary<string, SearchEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in roots.Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r)))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase)) continue;

                    if (!discovered.ContainsKey(name))
                    {
                        discovered[name] = new SearchEntry(
                            Id: $"app:{name}",
                            Title: name,
                            Subtitle: "Application",
                            TargetPath: file,
                            Kind: "app");
                    }
                }
            }
            catch
            {
                // Ignore protected Start Menu subfolders
            }
        }

        lock (_lock)
        {
            _appEntries.Clear();
            _appEntries.AddRange(discovered.Values.OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase));
        }
    }

    public void SetEntriesForTesting(IEnumerable<SearchEntry> entries)
    {
        lock (_lock)
        {
            _appEntries.Clear();
            _appEntries.AddRange(entries);
        }
    }

    public IReadOnlyList<SearchEntry> GetAllApps()
    {
        lock (_lock)
        {
            return _appEntries.ToList();
        }
    }

    public IReadOnlyList<SearchEntry> Search(string query, IReadOnlyList<ZoneSnapshot>? roomZones = null, int maxResults = 10)
    {
        var pool = new List<SearchEntry>();
        lock (_lock)
        {
            pool.AddRange(_appEntries);
        }

        if (roomZones is not null)
        {
            foreach (var zone in roomZones)
            {
                if (!zone.IsTrash && !string.IsNullOrWhiteSpace(zone.FolderPath))
                {
                    pool.Add(new SearchEntry(
                        Id: $"zone:{zone.ZoneId}",
                        Title: zone.DisplayName,
                        Subtitle: $"Room Folder ({zone.TotalCount})",
                        TargetPath: zone.FolderPath,
                        Kind: "zone",
                        ZoneId: zone.ZoneId));
                }

                foreach (var item in zone.Items)
                {
                    pool.Add(new SearchEntry(
                        Id: $"file:{item.FullPath}",
                        Title: item.FileName,
                        Subtitle: $"In {zone.DisplayName}",
                        TargetPath: item.FullPath,
                        Kind: "file",
                        ZoneId: zone.ZoneId));
                }
            }
        }

        var trimmed = (query ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return pool.Take(maxResults).ToList();
        }

        return pool
            .Select(entry => (Entry: entry, Score: ScoreMatch(trimmed, entry.Title, entry.Subtitle)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Entry.Title.Length)
            .ThenBy(x => x.Entry.Title, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .Select(x => x.Entry)
            .ToList();
    }

    public static int ScoreMatch(string query, string title, string subtitle)
    {
        if (string.IsNullOrWhiteSpace(query) || string.IsNullOrWhiteSpace(title))
        {
            return 0;
        }

        var q = query.ToLowerInvariant();
        var t = title.ToLowerInvariant();

        if (t == q) return 1000;
        if (t.StartsWith(q, StringComparison.Ordinal)) return 850 - System.Math.Min(100, t.Length - q.Length);

        // Word-boundary match (e.g., "code" matching "Visual Studio Code")
        var words = t.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(q, StringComparison.Ordinal))) return 700;

        // Acronym match (e.g., "vsc" matching "Visual Studio Code")
        if (words.Length >= q.Length)
        {
            var acronym = new string(words.Select(w => w[0]).ToArray());
            if (acronym.StartsWith(q, StringComparison.Ordinal)) return 620;
        }

        // Substring match
        var containsIdx = t.IndexOf(q, StringComparison.Ordinal);
        if (containsIdx >= 0) return 500 - System.Math.Min(100, containsIdx);

        // Ordered subsequence fuzzy match
        var qi = 0;
        var consecutive = 0;
        var bonus = 0;
        for (var ti = 0; ti < t.Length && qi < q.Length; ti++)
        {
            if (t[ti] == q[qi])
            {
                qi++;
                consecutive++;
                bonus += consecutive * 8;
            }
            else
            {
                consecutive = 0;
            }
        }
        if (qi == q.Length) return 220 + System.Math.Min(150, bonus);

        // Fallback subtitle match
        if (!string.IsNullOrWhiteSpace(subtitle) && subtitle.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return 120;
        }

        return 0;
    }

    public static bool Launch(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return false;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = targetPath,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
