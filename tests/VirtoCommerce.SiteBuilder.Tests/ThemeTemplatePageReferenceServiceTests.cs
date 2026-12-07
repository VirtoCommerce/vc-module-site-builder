using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VirtoCommerce.SiteBuilder.Data.Models;
using VirtoCommerce.SiteBuilder.Data.Repositories;
using VirtoCommerce.SiteBuilder.Data.Services;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

public sealed class ThemeTemplatePageReferenceServiceTests : IAsyncDisposable
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = $"site-builder-template-references-{Guid.NewGuid():N}",
        Mode = SqliteOpenMode.Memory,
        Cache = SqliteCacheMode.Shared,
    }.ToString();

    private SqliteConnection _anchor;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FindAsync_PagesWhoseSettingsNameTheTemplate_AnswersEachPageOnceWithWhetherItsPublishedVersionNamesIt()
    {
        await CreateDatabaseAsync();
        await AddPageAsync("g1", "store", "Spring sale", "/spring", ("Published", Page("page.landing")), ("Draft", Page("page.landing")));
        await AddPageAsync("g2", "store", "Summer", "/summer", ("Published", Page("page.other")), ("Draft", Page("page.landing")));
        // the key as a section's text, a longer key, an archived version and another store do not name it
        await AddPageAsync("g3", "store", "Text", "/text", ("Draft", """{ "settings": {}, "content": [ { "id": "a", "type": "text", "text": "page.landing" } ] }"""));
        await AddPageAsync("g4", "store", "Longer", "/longer", ("Draft", Page("page.landing-2")));
        await AddPageAsync("g5", "store", "Archived", "/archived", ("Archived", Page("page.landing")));
        await AddPageAsync("g6", "other", "Other store", "/other", ("Draft", Page("page.landing")));

        var result = await Service().FindAsync("store", "page.landing", Ct);

        Assert.Equal([("g1", "Spring sale", "/spring", true), ("g2", "Summer", "/summer", false)],
            result.Select(x => (x.Id, x.Name, x.Permalink, x.Published)));
        Assert.All(result, x => Assert.Equal("page", x.Kind));
    }

    [Fact]
    public async Task FindAsync_LegacyArrayPage_ReadsItsSettings()
    {
        await CreateDatabaseAsync();
        await AddPageAsync("g1", "store", "Legacy", "/legacy", ("Draft", """[ { "template": "page.landing" }, { "id": "a", "type": "text" } ]"""));

        var result = await Service().FindAsync("store", "page.landing", Ct);

        Assert.Equal("g1", Assert.Single(result).Id);
    }

    public async ValueTask DisposeAsync()
    {
        if (_anchor != null)
        {
            await _anchor.DisposeAsync();
        }
    }

    private ThemeTemplatePageReferenceService Service() => new(() => new SiteBuilderRepository(CreateContext()));

    private static string Page(string template) => $$"""{ "settings": { "template": "{{template}}" }, "content": [] }""";

    private SiteBuilderDbContext CreateContext() => new(new DbContextOptionsBuilder<SiteBuilderDbContext>().UseSqlite(_connectionString).Options);

    private async Task CreateDatabaseAsync()
    {
        _anchor = new SqliteConnection(_connectionString);
        await _anchor.OpenAsync(Ct);
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync(Ct);
    }

    private async Task AddPageAsync(string groupId, string storeId, string name, string permalink, params (string Status, string Content)[] versions)
    {
        await using var context = CreateContext();
        context.Add(new GroupedSiteBuilderPageEntity { Id = groupId, StoreId = storeId, Name = name, Permalink = permalink, CultureName = "en-US" });
        foreach (var (status, content) in versions)
        {
            var id = Guid.NewGuid().ToString("N");
            context.Add(new SiteBuilderPageEntity
            {
                Id = id,
                GroupId = groupId,
                StoreId = storeId,
                Status = status,
                Content = new SiteBuilderContentEntity { Id = id, PageContent = content },
            });
        }

        await context.SaveChangesAsync(Ct);
    }
}
