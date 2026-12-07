using System;
using System.Collections.Generic;
using System.IO;
using CozyPortal.Core.Models;
using CozyPortal.Core.Services;
using Xunit;

namespace CozyPortal.Core.Tests;

public sealed class RoomFileServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly FakeRecycleBin _recycleBin = new();
    private readonly ConfigService _configService;
    private readonly RoomConfig _config;
    private readonly RoomFileService _fileService;

    public RoomFileServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "CozyPortalTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
        var cfgPath = Path.Combine(_tempRoot, "config.json");
        var wsRoot = Path.Combine(_tempRoot, "Workspace");
        _configService = new ConfigService(cfgPath, wsRoot);
        _config = _configService.LoadOrCreate();
        _fileService = new RoomFileService(_config, _recycleBin);
    }

    [Fact]
    public void HandleDrop_MovesFileWithCollisionRenameAndSupportsUndo()
    {
        var srcDir = Path.Combine(_tempRoot, "Downloads");
        Directory.CreateDirectory(srcDir);

        var firstFile = Path.Combine(srcDir, "notes.pdf");
        var secondFile = Path.Combine(srcDir, "notes.pdf");
        File.WriteAllText(firstFile, "v1");

        var r1 = _fileService.HandleDrop("bookshelf", new[] { firstFile });
        Assert.True(r1.Success);
        Assert.Equal("shelve", r1.EffectType);
        Assert.False(File.Exists(firstFile));

        // Drop another file with identical filename -> should auto-rename to notes (1).pdf
        File.WriteAllText(secondFile, "v2");
        var r2 = _fileService.HandleDrop("bookshelf", new[] { secondFile });
        Assert.True(r2.Success);
        Assert.Contains("notes (1).pdf", r2.FileNames);

        var shelf = _fileService.GetZoneSnapshot(_fileService.FindZone("bookshelf")!);
        Assert.Equal(2, shelf.TotalCount);

        // Undo second drop -> restores notes.pdf to Downloads
        Assert.True(_fileService.CanUndo);
        var undo = _fileService.UndoLastAction();
        Assert.True(undo.Success);
        Assert.True(File.Exists(secondFile));
        Assert.Equal("v2", File.ReadAllText(secondFile));
    }

    [Fact]
    public void HandleDrop_TrashZone_DelegatesToRecycleBinProvider()
    {
        var srcFile = Path.Combine(_tempRoot, "old_video.mp4");
        File.WriteAllText(srcFile, "dummy");

        var result = _fileService.HandleDrop("trash", new[] { srcFile });
        Assert.True(result.Success);
        Assert.Equal("trash", result.EffectType);
        Assert.Single(_recycleBin.RecycledPaths);
        Assert.Equal(srcFile, _recycleBin.RecycledPaths[0]);
    }

    [Fact]
    public void SaveScreenshotAndQuickNote_PopulateCorkboardSnapshot()
    {
        _fileService.SaveScreenshotToCorkboard(new byte[] { 137, 80, 78, 71 });
        _fileService.CreateQuickNote("Buy oat milk");

        var board = _fileService.GetZoneSnapshot(_fileService.FindZone("corkboard")!);
        Assert.Equal(2, board.TotalCount);
        Assert.All(board.Items, item => Assert.InRange(item.TiltDeg, -5.0, 5.0));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    private sealed class FakeRecycleBin : IRecycleBinProvider
    {
        public List<string> RecycledPaths { get; } = new();
        public bool SendToRecycleBin(string path)
        {
            RecycledPaths.Add(path);
            if (File.Exists(path)) File.Delete(path);
            return true;
        }
    }
}
