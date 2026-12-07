using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VirtoCommerce.AssetsModule.Core.Assets;
using VirtoCommerce.Platform.Core.Exceptions;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

// The platform's asset library: files by their library path, with the public link a CDN would give them.
internal sealed class FakeAssetLibrary : IBlobStorageProvider, IBlobUrlResolver
{
    public const string PublicBase = "https://cdn.example/assets";

    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    public List<string> Written { get; } = [];

    // The platform's list of file extensions refuses a write with this message.
    public string RefusedWrite { get; set; }

    // The first lookups wait, a short while at most, until this many have come, as calls at once would.
    public int ConcurrentLookups { get; set; }

    private readonly TaskCompletionSource _lookupsMet = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _lookups;

    // The resolver escapes the path; the file system library gives a stored file's link as it is, spaces and all.
    public string GetAbsoluteUrl(string blobKey) => PublicBase + "/" + blobKey.TrimStart('/').Replace(" ", "%20", StringComparison.Ordinal);

    public async Task<BlobInfo> GetBlobInfoAsync(string blobUrl)
    {
        var lookup = Interlocked.Increment(ref _lookups);
        if (lookup <= ConcurrentLookups)
        {
            if (lookup == ConcurrentLookups)
            {
                _lookupsMet.TrySetResult();
            }

            await Task.WhenAny(_lookupsMet.Task, Task.Delay(TimeSpan.FromMilliseconds(500)));
        }

        return Files.TryGetValue(blobUrl, out var bytes)
            ? new BlobInfo { Name = Path.GetFileName(blobUrl), RelativeUrl = blobUrl, Url = PublicBase + blobUrl, Size = bytes.Length }
            : null;
    }

    public Task<Stream> OpenReadAsync(string blobUrl) => Task.FromResult<Stream>(new MemoryStream(Files[blobUrl]));

    public Task<Stream> OpenWriteAsync(string blobUrl)
    {
        if (RefusedWrite != null)
        {
            throw new PlatformException(RefusedWrite);
        }

        return Task.FromResult<Stream>(new WriteStream(bytes =>
        {
            Files[blobUrl] = bytes;
            Written.Add(blobUrl);
        }));
    }

    public Task<BlobEntrySearchResult> SearchAsync(string folderUrl, string keyword) => throw new NotSupportedException();
    public Task CreateFolderAsync(BlobFolder folder) => throw new NotSupportedException();
    public Stream OpenRead(string blobUrl) => throw new NotSupportedException();
    public Stream OpenWrite(string blobUrl) => throw new NotSupportedException();
    public Task RemoveAsync(string[] urls) => throw new NotSupportedException();
    public void Move(string srcUrl, string destUrl) => throw new NotSupportedException();
    public Task MoveAsyncPublic(string srcUrl, string destUrl) => throw new NotSupportedException();
    public void Copy(string srcUrl, string destUrl) => throw new NotSupportedException();
    public Task CopyAsync(string srcUrl, string destUrl) => throw new NotSupportedException();

    private sealed class WriteStream(Action<byte[]> written) : MemoryStream
    {
        public override ValueTask DisposeAsync()
        {
            written(ToArray());
            return base.DisposeAsync();
        }
    }
}
