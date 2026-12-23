using VirtoCommerce.SiteBuilder.Core.Theme;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>A theme's files for a reader that must not write: until the copy out of the theme folder is done, they are the theme folder's.</summary>
public class ReadOnlyThemeStorage(IThemeStorage storage) : IThemeStorage
{
    public virtual string ThemeName => storage.ThemeName;

    public virtual string GetPath(string file) => storage.GetPath(file);

    public virtual string GetDraftPath(string file) => storage.GetDraftPath(file);

    public virtual string GetLivePath(string draftFile) => storage.GetLivePath(draftFile);

    public virtual Task<bool> ExistsAsync(string file) => storage.ExistsAsync(file);

    public virtual Task<string> ReadAsync(string file) => storage.ReadAsync(file);

    public virtual Task<T> ReadJsonAsync<T>(string file) where T : class => storage.ReadJsonAsync<T>(file);

    public virtual Task<IList<string>> ListFilesAsync(string folder) => storage.ListFilesAsync(folder);

    public virtual Task<IList<string>> ListFoldersAsync(string folder) => storage.ListFoldersAsync(folder);

    public virtual Task<int?> GetCurrentPublicationAsync() => storage.GetCurrentPublicationAsync();

    public virtual Task<int> GetNextPublicationAsync() => storage.GetNextPublicationAsync();

    public virtual Task<ThemePublicationRecord> GetPublicationRecordAsync(int publication) => storage.GetPublicationRecordAsync(publication);

    public virtual Task<string> ReadSnapshotAsync(int publication, string language) => storage.ReadSnapshotAsync(publication, language);

    public virtual Task WriteAsync(string file, string content) => Task.FromException(CreateReadOnlyException());

    public virtual Task WriteJsonAsync<T>(string file, T value) where T : class => Task.FromException(CreateReadOnlyException());

    public virtual Task RemoveAsync(IEnumerable<string> files) => Task.FromException(CreateReadOnlyException());

    public virtual Task SetCurrentPublicationAsync(int publication) => Task.FromException(CreateReadOnlyException());

    public virtual Task WritePublicationRecordAsync(int publication, ThemePublicationRecord record) => Task.FromException(CreateReadOnlyException());

    public virtual Task WriteSnapshotAsync(int publication, string language, string content) => Task.FromException(CreateReadOnlyException());

    public virtual Task RemovePublicationAsync(int publication) => Task.FromException(CreateReadOnlyException());

    protected virtual InvalidOperationException CreateReadOnlyException() =>
        new($"The files of theme '{ThemeName}' are open for reading only: open them with IThemeStorageFactory.OpenAsync to write.");
}
