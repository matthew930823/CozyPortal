using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using CozyPortal.Core.Models;

namespace CozyPortal.App.Services;

public sealed record ResolvedShortcutInfo(
    string? TargetExecutablePath,
    string? PrimaryProcessStem,
    IReadOnlyList<string> CandidateProcessStems);

/// <summary>
/// Resolves Windows .lnk shortcuts via native COM IShellLinkW so Dock items accurately
/// match running processes and open windows (including Squirrel/Electron launchers like Discord).
/// </summary>
public sealed class ShortcutResolver
{
    private readonly ConcurrentDictionary<string, ResolvedShortcutInfo> _cache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string[]> KnownAppAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["googlechrome"] = ["chrome"],
        ["microsoftedge"] = ["msedge"],
        ["visualstudiocode"] = ["code"],
        ["vscode"] = ["code"],
        ["fileexplorer"] = ["explorer"],
        ["windowssecurity"] = ["sechealthui"],
        ["windowsterminal"] = ["windowsterminal"],
        ["word"] = ["winword"],
        ["excel"] = ["excel"],
        ["powerpoint"] = ["powerpnt"],
        ["notepad"] = ["notepad"],
        ["blender"] = ["blender"],
        ["aseprite"] = ["aseprite"],
        ["discord"] = ["discord"],
        ["spotify"] = ["spotify"],
        ["steam"] = ["steam", "steamwebhelper"],
        ["antigravity"] = ["antigravity"]
    };

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
    }

    public ResolvedShortcutInfo Resolve(PinnedAppItem app)
    {
        return _cache.GetOrAdd(app.TargetPath, _ => ComputeResolution(app));
    }

    public bool MatchesWindow(PinnedAppItem app, OpenWindowInfo win)
    {
        var info = Resolve(app);

        // 1. Direct executable path match (highest accuracy!)
        if (!string.IsNullOrWhiteSpace(info.TargetExecutablePath) &&
            !string.IsNullOrWhiteSpace(win.ExecutablePath) &&
            string.Equals(info.TargetExecutablePath, win.ExecutablePath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 2. Process name match against resolved target or Squirrel --processStart exe
        var winProc = NormalizeToken(win.ProcessName);
        foreach (var candidate in info.CandidateProcessStems)
        {
            if (string.Equals(winProc, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // 3. Fallback: normalized app title equals process name (e.g., "Aseprite" -> "Aseprite")
        var normTitle = NormalizeToken(app.Title);
        if (!string.IsNullOrEmpty(normTitle) && normTitle.Length >= 3)
        {
            if (string.Equals(normTitle, winProc, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (KnownAppAliases.TryGetValue(normTitle, out var aliases))
            {
                foreach (var alias in aliases)
                {
                    if (string.Equals(alias, winProc, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static ResolvedShortcutInfo ComputeResolution(PinnedAppItem app)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? resolvedExe = null;
        string? primaryStem = null;

        var ext = Path.GetExtension(app.TargetPath);
        if (string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase))
        {
            resolvedExe = app.TargetPath;
            primaryStem = NormalizeToken(Path.GetFileNameWithoutExtension(app.TargetPath));
            if (!string.IsNullOrEmpty(primaryStem)) candidates.Add(primaryStem);
        }
        else if (string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(app.TargetPath))
        {
            try
            {
                var link = (IShellLinkW)new ShellLink();
                var file = (IPersistFile)link;
                file.Load(app.TargetPath, 0);

                var pathBuf = new StringBuilder(512);
                link.GetPath(pathBuf, pathBuf.Capacity, IntPtr.Zero, 0);
                var target = pathBuf.ToString().Trim();

                var argsBuf = new StringBuilder(512);
                link.GetArguments(argsBuf, argsBuf.Capacity);
                var args = argsBuf.ToString();

                // Handle Squirrel/Electron launchers (e.g., Update.exe --processStart Discord.exe)
                var procStartMatch = Regex.Match(args, @"--processStart\s+""?([^\s""]+?)""?(?:\s|$)", RegexOptions.IgnoreCase);
                if (procStartMatch.Success)
                {
                    var realExeName = Path.GetFileNameWithoutExtension(procStartMatch.Groups[1].Value);
                    var stem = NormalizeToken(realExeName);
                    if (!string.IsNullOrEmpty(stem))
                    {
                        primaryStem = stem;
                        candidates.Add(stem);
                    }
                }

                if (!string.IsNullOrWhiteSpace(target))
                {
                    var stem = NormalizeToken(Path.GetFileNameWithoutExtension(target));
                    // Avoid treating generic Update.exe / launcher.exe as the app's own executable!
                    var isGenericUpdater = stem is "update" or "squirrel" or "launcher" or "cmd" or "powershell";
                    if (!isGenericUpdater)
                    {
                        resolvedExe = target;
                        primaryStem ??= stem;
                        if (!string.IsNullOrEmpty(stem)) candidates.Add(stem);
                    }
                }
            }
            catch
            {
                // Non-standard or UWP shell link; fall back to title/alias matching cleanly
            }
        }

        var titleNorm = NormalizeToken(app.Title);
        if (KnownAppAliases.TryGetValue(titleNorm, out var aliasList))
        {
            foreach (var a in aliasList) candidates.Add(a);
        }

        return new ResolvedShortcutInfo(resolvedExe, primaryStem, new List<string>(candidates));
    }

    private static string NormalizeToken(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }
}
