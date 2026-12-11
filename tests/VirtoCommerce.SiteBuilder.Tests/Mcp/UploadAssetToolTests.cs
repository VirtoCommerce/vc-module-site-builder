using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.MCP.Services;
using VirtoCommerce.SiteBuilder.MCP.Tools;
using Xunit;
using static VirtoCommerce.SiteBuilder.Tests.Mcp.McpTestContext;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

public sealed class UploadAssetToolTests : IAsyncDisposable
{
    private const string Tool = "upload_asset";
    private const string AssetCreate = "platform:asset:create";
    private const string Library = "/stores/store-a/Page Builder";

    private static readonly byte[] _png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 1, 2, 3];
    private static readonly byte[] _otherPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 9, 9, 9];
    private static readonly byte[] _woff2 = [.. "wOF2"u8, 0x00, 0x01, 0x00, 0x00, 7, 7];

    private readonly McpTestContext _context = new();

    // Library paths that a page or a Shared Component of store-a names.
    private readonly HashSet<string> _named = new(StringComparer.Ordinal);

    public UploadAssetToolTests()
    {
        _context.AssetReferences
            .Setup(x => x.SearchReferencesAsync(It.IsAny<SiteBuilderAssetReferencesSearchCriteria>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SiteBuilderAssetReferencesSearchCriteria criteria, CancellationToken _) => new SiteBuilderAssetReferencesSearchResult
            {
                Results = criteria.AssetUrls
                    .Select(url => new SiteBuilderAssetReference { AssetUrl = url, ReferencesCount = criteria.StoreId == StoreA && _named.Contains(url) ? 1 : 0 })
                    .ToList(),
            });
    }

    public ValueTask DisposeAsync() => _context.DisposeAsync();

    private static McpTestUser Uploader() => McpTestUser.Create("uploader").WithPermissions(Permissions.Read, Permissions.Update, AssetCreate);

    private Task<McpToolCallResult> UploadAsync(object arguments, McpTestUser user = null) =>
        _context.CallAsync(user ?? Uploader(), Tool, arguments);

    private async Task<AssetUpload> UploadedAsync(object arguments) => (await UploadAsync(arguments)).EnsureSucceeded().Read<AssetUpload>();

    [Fact]
    public void TheTool_NeedsBuilderUpdate_AndAssetCreate()
    {
        Assert.Contains(Tool, _context.Harness.GetVisibleToolNames(Uploader()));
        Assert.DoesNotContain(Tool, _context.Harness.GetVisibleToolNames(McpTestUser.Create("editor").WithPermissions(Permissions.Read, Permissions.Update)));
        Assert.DoesNotContain(Tool, _context.Harness.GetVisibleToolNames(McpTestUser.Create("reader").WithPermissions(Permissions.Read, AssetCreate)));
    }

    [Fact]
    public void TheTool_OnlyAdds_SoItIsNotDestructive_AndRepeatingItChangesNothing()
    {
        var annotations = _context.Harness.GetTool(Tool).ProtocolTool.Annotations;

        Assert.False(annotations.ReadOnlyHint);
        Assert.False(annotations.DestructiveHint);
        Assert.True(annotations.IdempotentHint);
    }

    [Fact]
    public async Task AnImage_GoesToTheStoresLibrary_WithItsPublicLink()
    {
        var upload = await UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Equal("added", upload.Outcome);
        Assert.Equal("PNG", upload.Type);
        Assert.False(upload.IsFont);
        Assert.Equal(Library, upload.FolderUrl);
        Assert.Equal($"{FakeAssetLibrary.PublicBase}/stores/store-a/Page Builder/logo.png", upload.Url);
        Assert.Equal(_png, _context.AssetLibrary.Files[$"{Library}/logo.png"]);
        Assert.Equal(upload.Url, upload.Changes.Single().To?.ToString());
        Assert.Contains("logo_url", upload.NextStep);
    }

    [Fact]
    public async Task TheAnswer_GivesThePlatformsRequestLimit_AndTheLargestFileItLetsThrough()
    {
        var upload = await UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Equal(McpOptions.DefaultMaxRequestBodySize, upload.MaxRequestBytes);
        AssertLargestThatFits(McpOptions.DefaultMaxRequestBodySize, upload.MaxCallFileBytes);
    }

    [Fact]
    public async Task ARaisedRequestLimit_IsWhatTheAnswerGives_UpToTheToolsOwn10MB()
    {
        _context.McpOptions.MaxRequestBodySize = 3 * 1024 * 1024;
        var raised = await UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Equal(3 * 1024 * 1024, raised.MaxRequestBytes);
        AssertLargestThatFits(3 * 1024 * 1024, raised.MaxCallFileBytes);

        _context.McpOptions.MaxRequestBodySize = 0;
        var unlimited = await UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Null(unlimited.MaxRequestBytes);
        Assert.Equal(10 * 1024 * 1024, unlimited.MaxCallFileBytes);
    }

    [Theory]
    [InlineData("logo.png", null)]
    [InlineData(null, null)]
    [InlineData(null, "not/a folder!")]
    public async Task ACallWithoutAFile_SaysTheLimit_WhateverElseItLacks(string fileName, string folder)
    {
        _context.McpOptions.MaxRequestBodySize = 2 * 1024 * 1024;

        var result = await UploadAsync(new { store_id = StoreA, file_name = fileName, folder });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("calls of up to 2,097,152 bytes (MCP:MaxRequestBodySize)", result.Error);
    }

    // The file's base64 and the call around it fit the limit, and three bytes more would not.
    private static void AssertLargestThatFits(long limit, long file)
    {
        Assert.True(Base64Length(file) + AssetUploads.RequestOverheadBytes <= limit);
        Assert.True(Base64Length(file + 3) + AssetUploads.RequestOverheadBytes > limit);
    }

    private static long Base64Length(long bytes) => (bytes + 2) / 3 * 4;

    [Fact]
    public async Task ADryRun_ChecksTheFile_AndWritesNothing()
    {
        var upload = await UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png), dryRun = true });

        Assert.True(upload.DryRun);
        Assert.Equal("added", upload.Outcome);
        Assert.Equal($"{FakeAssetLibrary.PublicBase}/stores/store-a/Page Builder/logo.png", upload.Url);
        Assert.Empty(_context.AssetLibrary.Written);
        Assert.Contains("without dryRun", upload.NextStep);
    }

    [Fact]
    public async Task TheSameFileAgain_ChangesNothing()
    {
        _context.AssetLibrary.Files[$"{Library}/logo.png"] = _png;

        var upload = await UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Equal("unchanged", upload.Outcome);
        Assert.Empty(upload.Changes);
        Assert.Empty(_context.AssetLibrary.Written);
    }

    [Fact]
    public async Task OtherContentUnderATakenName_IsKeptUnderANameWithItsHash_AndTheFileThereStays()
    {
        _context.AssetLibrary.Files[$"{Library}/logo.png"] = _otherPng;

        var upload = await UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Equal("added", upload.Outcome);
        Assert.Matches("^logo-[0-9a-f]{8}\\.png$", upload.FileName);
        Assert.Equal(_otherPng, _context.AssetLibrary.Files[$"{Library}/logo.png"]);
        Assert.Equal(_png, _context.AssetLibrary.Files[$"{Library}/{upload.FileName}"]);
        Assert.Contains("writes over no file it finds", upload.Note);

        var again = await UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) });
        Assert.Equal("unchanged", again.Outcome);
        Assert.Equal(upload.FileName, again.FileName);
    }

    [Fact]
    public async Task TwoCallsAtOnce_UnderOneName_KeepBothFiles()
    {
        _context.AssetLibrary.ConcurrentLookups = 2;

        var uploads = await Task.WhenAll(
            UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) }),
            UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_otherPng) }));

        Assert.Equal(2, uploads.Select(x => x.Url).Distinct().Count());
        Assert.Equal(2, _context.AssetLibrary.Files.Count);
    }

    [Fact]
    public async Task AFreeNameThatAPageNames_IsKeptUnderANameWithItsHash_SoNoCustomerSeesTheFileYet()
    {
        _named.Add($"{Library}/brand/hero.png");

        var upload = await UploadedAsync(new { store_id = StoreA, folder = "brand", file_name = "hero.png", file = Convert.ToBase64String(_png) });

        Assert.Equal("added", upload.Outcome);
        Assert.Matches("^hero-[0-9a-f]{8}\\.png$", upload.FileName);
        Assert.DoesNotContain($"{Library}/brand/hero.png", _context.AssetLibrary.Files.Keys);
        Assert.Equal(_png, _context.AssetLibrary.Files[$"{Library}/brand/{upload.FileName}"]);
        Assert.Contains("A page or a Shared Component of the store names 'hero.png'", upload.Note);
    }

    [Fact]
    public async Task ANameThatTheHashedNameAlsoHoldsOtherContentUnder_IsRefused()
    {
        _context.AssetLibrary.Files[$"{Library}/logo.png"] = _otherPng;
        var hashed = (await UploadedAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) })).FileName;
        _context.AssetLibrary.Files[$"{Library}/{hashed}"] = _otherPng;

        var result = await UploadAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains($"'logo.png' and '{hashed}' in '{Library}' are both taken", result.Error);
    }

    [Fact]
    public async Task ANameThatAPageNames_WhoseHashedNameAPageNamesToo_IsRefused()
    {
        _named.Add($"{Library}/hero.png");
        var hashed = (await UploadAsync(new { store_id = StoreA, file_name = "hero.png", file = Convert.ToBase64String(_png), dryRun = true }))
            .EnsureSucceeded().Read<AssetUpload>().FileName;
        _named.Add($"{Library}/{hashed}");

        var result = await UploadAsync(new { store_id = StoreA, file_name = "hero.png", file = Convert.ToBase64String(_png) });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains($"'hero.png' and '{hashed}' in '{Library}' are both taken", result.Error);
        Assert.Empty(_context.AssetLibrary.Files);
    }

    [Theory]
    [InlineData("00010000AAAAAAAAAAAAAAAA", "acme.ttf", "TTF", true)]
    [InlineData("74727565AAAAAAAAAAAAAAAA", "acme.ttf", "TTF", true)]
    [InlineData("00010000AAAAAAAAAAAAAAAA", "acme.otf", "TTF", true)]
    [InlineData("4F54544FAAAAAAAAAAAAAAAA", "acme.otf", "OTF", true)]
    [InlineData("774F4646AAAAAAAAAAAAAAAA", "acme.woff", "WOFF", true)]
    [InlineData("00000100AAAAAAAAAAAAAAAA", "favicon.ico", "ICO", false)]
    [InlineData("474946383961AAAAAAAAAAAA", "logo.gif", "GIF", false)]
    [InlineData("474946383761AAAAAAAAAAAA", "logo.gif", "GIF", false)]
    [InlineData("52494646AAAAAAAA57454250", "logo.webp", "WebP", false)]
    [InlineData("FFD8FFE0AAAAAAAAAAAAAAAA", "logo.jpg", "JPEG", false)]
    public async Task EachTypeTaken_IsKnownByItsFirstBytes(string hex, string fileName, string type, bool isFont)
    {
        var upload = await UploadedAsync(new { store_id = StoreA, file_name = fileName, file = Convert.ToBase64String(Convert.FromHexString(hex)) });

        Assert.Equal(type, upload.Type);
        Assert.Equal(isFont, upload.IsFont);
    }

    [Theory]
    [InlineData("../../x.png")]
    [InlineData("a\\b\\x.png")]
    [InlineData("C:\\a\\x.png")]
    [InlineData("/stores/store-b/Page Builder/x.png")]
    public async Task AFileNameWithAPath_KeepsOnlyItsName_InTheStoresLibrary(string fileName)
    {
        var upload = await UploadedAsync(new { store_id = StoreA, file_name = fileName, file = Convert.ToBase64String(_png) });

        Assert.Equal("x.png", upload.FileName);
        Assert.Equal([$"{Library}/x.png"], _context.AssetLibrary.Written);
        Assert.Equal($"Kept as 'x.png' in '{Library}': file_name is a name only, and a folder is given as folder.", upload.Note);
    }

    [Fact]
    public async Task AFont_GoesToItsFolder_AndPointsToTheStyles()
    {
        var upload = await UploadedAsync(new { store_id = StoreA, folder = "fonts/headings", file_name = "acme-sans-700.woff2", file = Convert.ToBase64String(_woff2) });

        Assert.Equal("WOFF2", upload.Type);
        Assert.True(upload.IsFont);
        Assert.Equal($"{Library}/fonts/headings", upload.FolderUrl);
        Assert.True(_context.AssetLibrary.Files.ContainsKey($"{Library}/fonts/headings/acme-sans-700.woff2"));
        Assert.Contains("'styles'", upload.NextStep);
    }

    [Fact]
    public async Task AName_KeepsLatinLettersDigitsAndDashes()
    {
        var upload = await UploadedAsync(new { store_id = StoreA, file_name = "My logo (1).png", file = Convert.ToBase64String(_png) });

        Assert.Equal("My-logo--1-.png", upload.FileName);
        Assert.Contains("Kept as", upload.Note);
    }

    [Theory]
    [InlineData("logo.svg", "SVG files are not taken")]
    [InlineData("logo.jpg", "holds a PNG file by its first bytes: name it .png")]
    [InlineData("logo", "needs a Latin letter or digit and an extension")]
    public async Task AFileOfAnotherTypeOrName_IsRefused(string fileName, string error)
    {
        var result = await UploadAsync(new { store_id = StoreA, file_name = fileName, file = Convert.ToBase64String(_png) });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains(error, result.Error);
        Assert.Empty(_context.AssetLibrary.Written);
    }

    [Fact]
    public async Task ContentThatIsNoImageOrFont_IsRefused_WhateverItsName()
    {
        var result = await UploadAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String("<svg onload=alert(1)>"u8.ToArray()) });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("is not a JPEG, PNG, GIF, WebP or ICO image", result.Error);
    }

    [Fact]
    public async Task AFileOver10MB_IsRefused()
    {
        var big = new byte[10 * 1024 * 1024 + 1];
        _png.CopyTo(big, 0);

        var result = await UploadAsync(new { store_id = StoreA, file_name = "big.png", file = Convert.ToBase64String(big) });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("at most", result.Error);
    }

    [Theory]
    [InlineData("../store-b")]
    [InlineData("brand/../../store-b")]
    [InlineData("brand/.hidden")]
    [InlineData("brand//logos")]
    [InlineData("a/b/c/d/e/f")]
    public async Task AFolderOutsideTheStoresLibrary_IsRefused(string folder)
    {
        var result = await UploadAsync(new { store_id = StoreA, folder, file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("is not a folder of the store's library", result.Error);
        Assert.Empty(_context.AssetLibrary.Written);
    }

    [Fact]
    public async Task ANameOrAFolderOver100Characters_IsRefused_WithTheRule()
    {
        var longName = await UploadAsync(new { store_id = StoreA, file_name = new string('a', 97) + ".png", file = Convert.ToBase64String(_png) });
        var longFolder = await UploadAsync(new { store_id = StoreA, folder = new string('a', 101), file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Contains("is longer than 100 characters", longName.Error);
        Assert.Contains("at most 5 folders and 100 characters", longFolder.Error);
        Assert.Empty(_context.AssetLibrary.Written);
    }

    [Fact]
    public async Task AStoreEditor_IsRefusedAnotherStoresLibrary()
    {
        var user = McpTestUser.Create("store-a-uploader")
            .WithScopedPermission(Permissions.Read, StoreScope, StoreA)
            .WithPermissions(Permissions.Update, AssetCreate);

        var allowed = await UploadAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) }, user);
        var refused = await UploadAsync(new { store_id = StoreB, file_name = "logo.png", file = Convert.ToBase64String(_png) }, user);

        Assert.Equal(McpToolCallOutcome.Succeeded, allowed.Outcome);
        Assert.Equal(McpToolCallOutcome.Forbidden, refused.Outcome);
        Assert.DoesNotContain("/stores/store-b/Page Builder/logo.png", _context.AssetLibrary.Files.Keys);
    }

    [Fact]
    public async Task AnUnknownStore_IsRefused()
    {
        var result = await UploadAsync(new { store_id = "nowhere", file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("Store 'nowhere' was not found", result.Error);
        Assert.Empty(_context.AssetLibrary.Written);
    }

    [Fact]
    public async Task AFilePathThatReachesTheServer_SaysTheHookIsMissing()
    {
        var result = await UploadAsync(new { store_id = StoreA, file_path = "/home/me/logo.png" });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("file_path reached the server, so the client's file hook is not installed", result.Error);
    }

    [Fact]
    public void TheTool_TakesAFileOrAPath_AndNoWebAddress()
    {
        var schema = _context.Harness.GetTool(Tool).ProtocolTool.InputSchema.GetRawText();

        Assert.Contains("\"file_path\"", schema);
        Assert.DoesNotContain("\"file_url\"", schema);
    }

    [Fact]
    public async Task AWriteTheLibraryRefuses_IsTheToolsError()
    {
        _context.AssetLibrary.RefusedWrite = "The file extension .png is not allowed.";

        var result = await UploadAsync(new { store_id = StoreA, file_name = "logo.png", file = Convert.ToBase64String(_png) });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("The asset library refused the file: The file extension .png is not allowed.", result.Error);
    }
}
