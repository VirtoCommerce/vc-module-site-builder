using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Moq;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Data.Services;
using Xunit;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants;

namespace VirtoCommerce.SiteBuilder.Tests;

public class PagesMigrationServiceTests
{
    private readonly Mock<IGroupedPageSearchService> _search = new();
    private readonly Mock<IGroupedPageService> _pages = new();
    private readonly Mock<ISettingsManager> _settings = new();
    private readonly Mock<ILogger<PagesMigrationService>> _logger = new();
    private readonly List<GroupedSiteBuilderPage> _groups = [Group("bad"), Group("good")];

    public PagesMigrationServiceTests()
    {
        _settings.Setup(x => x.GetObjectSettingAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((string name, string _, string _) => new ObjectSettingEntry { Name = name });
        _search.Setup(x => x.SearchAsync(It.IsAny<SiteBuilderPageSearchCriteria>(), It.IsAny<bool>()))
            .ReturnsAsync((SiteBuilderPageSearchCriteria criteria, bool _) => new GroupedSiteBuilderPageSearchResult { Results = _groups.Skip(criteria.Skip).ToList() });
        _pages.Setup(x => x.LoadContent("bad-page", It.IsAny<CancellationToken>())).ReturnsAsync("{ broken");
        _pages.Setup(x => x.LoadContent("good-page", It.IsAny<CancellationToken>())).ReturnsAsync("""{"settings":{"userGroups":"staff"},"content":[]}""");
    }

    [Fact]
    public async Task MigratePages_PageThatCannotBeRead_IsLogged_AndTheMigrationCompletes()
    {
        await Create().MigratePages();

        Assert.Equal("staff", _groups[1].UserGroups);
        _logger.Verify(x => x.Log(LogLevel.Warning, It.IsAny<EventId>(), It.Is<It.IsAnyType>((state, _) => state.ToString().Contains("bad")),
            It.IsNotNull<Exception>(), It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Once);
        VerifyFlag(Times.Once());
    }

    [Fact]
    public async Task MigratePages_SaveFails_LeavesTheFlagOff()
    {
        _pages.Setup(x => x.SaveChangesAsync(It.IsAny<IList<GroupedSiteBuilderPage>>())).ThrowsAsync(new InvalidOperationException("The database does not answer."));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Create().MigratePages());

        VerifyFlag(Times.Never());
    }

    [Fact]
    public async Task MigratePages_DatabaseDoesNotAnswerTheRead_LeavesTheFlagOff()
    {
        _pages.Setup(x => x.LoadContent("good-page", It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        await Assert.ThrowsAsync<TimeoutException>(() => Create().MigratePages());

        VerifyFlag(Times.Never());
    }

    private PagesMigrationService Create() => new(_search.Object, _pages.Object, _settings.Object, backgroundJob: null, _logger.Object);

    private void VerifyFlag(Times times) =>
        _settings.Verify(x => x.SaveObjectSettingsAsync(It.Is<IEnumerable<ObjectSettingEntry>>(entries =>
            entries.Any(entry => entry.Name == Settings.Migration.MetadataFromContentMigrated.Name))), times);

    private static GroupedSiteBuilderPage Group(string id) => new()
    {
        Id = id,
        Name = id,
        Pages = [new SiteBuilderPage { Id = $"{id}-page", Status = PageStatuses.Draft }],
    };
}
