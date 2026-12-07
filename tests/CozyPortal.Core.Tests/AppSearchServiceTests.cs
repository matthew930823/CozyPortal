using CozyPortal.Core.Models;
using CozyPortal.Core.Services;
using Xunit;

namespace CozyPortal.Core.Tests;

public sealed class AppSearchServiceTests
{
    [Fact]
    public void Search_PrioritizesExactPrefixAcronymAndFuzzy()
    {
        var search = new AppSearchService();
        search.SetEntriesForTesting(new[]
        {
            new SearchEntry("1", "Visual Studio Code", "Application", @"C:\code.lnk", "app"),
            new SearchEntry("2", "Spotify", "Application", @"C:\spotify.lnk", "app"),
            new SearchEntry("3", "Spotless Notes", "Application", @"C:\notes.lnk", "app"),
            new SearchEntry("4", "Blender", "Application", @"C:\blender.lnk", "app")
        });

        var exact = search.Search("spotify");
        Assert.Equal("Spotify", exact[0].Title);

        var acronym = search.Search("vsc");
        Assert.Single(acronym);
        Assert.Equal("Visual Studio Code", acronym[0].Title);

        var fuzzy = search.Search("bldr");
        Assert.Single(fuzzy);
        Assert.Equal("Blender", fuzzy[0].Title);
    }

    [Fact]
    public void ConfigService_ResolvesAutoThemeByHour()
    {
        Assert.Equal(ResolvedTheme.Day, ConfigService.ResolveTheme(ThemeMode.Auto, new System.DateTime(2026, 12, 6, 10, 0, 0)));
        Assert.Equal(ResolvedTheme.Sunset, ConfigService.ResolveTheme(ThemeMode.Auto, new System.DateTime(2026, 12, 6, 18, 0, 0)));
        Assert.Equal(ResolvedTheme.Night, ConfigService.ResolveTheme(ThemeMode.Auto, new System.DateTime(2026, 12, 6, 23, 0, 0)));
    }
}
