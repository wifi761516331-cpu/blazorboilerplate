using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using BlazorBoilerplate.Abstractions;

namespace Platform.Files.Web.Pages;

/// <summary>
/// 文件管理页交互逻辑（code-behind）。
/// BB 双端范式：上传用 Blazor 内置 InputFile（IBrowserFile，双端兼容）；
/// 下载经 HttpClient 取回内容后调 sfAdmin.downloadFile Blob 落盘（认证头由 HttpClient 统一携带）；
/// 提示与错误统一走 AntDesign IMessageService。
/// </summary>
public partial class Files
{
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;

    private static readonly ODataTableSource<StoredFileDto> DataSource = new(
        "api/files", new(["Name", "ContentType", "SizeBytes", "CreatedAtUtc"]));

    private ClaimsPrincipal? _user;
    private List<ODataSort> _sorts = [new("CreatedAtUtc", true)];
    protected List<StoredFileDto> _files = [];
    protected int _pageIndex = 1;
    protected int _pageSize = 23;
    protected int _total;
    protected string _search = "";
    protected string _sortKey = "time_desc";
    protected string? _fatalError;
    protected bool _loading = true;
    protected bool _uploading;
    protected readonly Dictionary<Guid, string> _thumbnails = new();

    protected bool _showPreview;
    protected bool _loadingPreview;
    protected StoredFileDto? _previewFile;
    protected string _previewKind = "";
    protected string? _previewDataUrl;
    protected string _previewText = "";

    protected int _maxUploadSizeMb = 50;
    private long MaxUploadBytes => _maxUploadSizeMb * 1024L * 1024L;
    private const long MaxThumbnailBytes = 5 * 1024 * 1024;
    private const long MaxPreviewBytes = 15 * 1024 * 1024;

    protected bool Can(string perm) => _user.HasPermission(perm);

    protected sealed override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
        await LoadAsync();
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;

    protected async Task RefreshAsync() => await LoadAsync();

    protected async Task LoadAsync()
    {
        _loading = true;
        _fatalError = null;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            try
            {
                var cfg = await client.GetApiAsync<FileConfigDto>("api/files/config", CancellationToken.None);
                if (cfg.Success && cfg.Data is { MaxUploadSizeMb: > 0 })
                    _maxUploadSizeMb = cfg.Data.MaxUploadSizeMb;
            }
            catch { /* 读取热配置失败时保持当前值 */ }

            var filters = string.IsNullOrWhiteSpace(_search)
                ? null
                : new[] { ODataQueryUrl.ContainsAny(_search, "Name") };
            var page = await DataSource.LoadAsync(client, new(_pageIndex, _pageSize, _sorts, filters), CancellationToken.None);
            _files = [.. page.Items];
            _total = (int)page.TotalCount;
            _ = LoadImageThumbnailsAsync(_files);
        }
        catch (ApiRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _files = [];
            _total = 0;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _files = [];
            _total = 0;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载失败：{ex.Message}");
            _files = [];
            _total = 0;
        }
        finally
        {
            _loading = false;
        }
    }

    protected async Task OnPageChangedAsync(PaginationEventArgs args)
    {
        _pageIndex = args.Page;
        _pageSize = args.PageSize;
        await LoadAsync();
    }

    protected async Task OnSortChangedAsync(string sortKey)
    {
        _sortKey = sortKey;
        _sorts = sortKey switch
        {
            "time_asc" => [new("CreatedAtUtc", false)],
            "name_asc" => [new("Name", false)],
            "size_desc" => [new("SizeBytes", true)],
            _ => [new("CreatedAtUtc", true)]
        };
        _pageIndex = 1;
        await LoadAsync();
    }

    protected static string FileExtension(string name)
    {
        var ext = Path.GetExtension(name)?.TrimStart('.');
        return string.IsNullOrWhiteSpace(ext) ? "FILE" : ext.ToUpperInvariant();
    }

    protected static string FileIconColor(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" => "#1677ff",
        ".pdf" => "#ff4d4f",
        ".xls" or ".xlsx" or ".csv" => "#52c41a",
        ".doc" or ".docx" => "#1677ff",
        ".zip" or ".rar" or ".7z" or ".gz" or ".tar" => "#722ed1",
        _ => "#8c8c8c"
    };

    protected static string PreviewKind(StoredFileDto file)
    {
        var ext = Path.GetExtension(file.Name).ToLowerInvariant();
        if (ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" or ".bmp" ||
            file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return "image";
        if (ext == ".pdf" || file.ContentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase))
            return "pdf";
        if (ext is ".mp4" or ".webm" or ".ogg" && file.ContentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
            return "video";
        if (ext is ".mp3" or ".wav" or ".ogg" || file.ContentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
            return "audio";
        if (ext is ".txt" or ".json" or ".xml" or ".csv" or ".md" or ".log" or ".yaml" or ".yml" or ".html" or ".css" or ".js" or ".cs" ||
            file.ContentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
            return "text";
        return "";
    }

    protected static bool CanPreview(StoredFileDto file) =>
        !string.IsNullOrEmpty(PreviewKind(file)) && file.SizeBytes <= MaxPreviewBytes;

    private async Task LoadImageThumbnailsAsync(List<StoredFileDto> files)
    {
        var imageFiles = files
            .Where(f => PreviewKind(f) == "image" && f.SizeBytes <= MaxThumbnailBytes && !_thumbnails.ContainsKey(f.Id))
            .ToList();
        if (imageFiles.Count == 0) return;

        var client = HttpClientFactory.CreateClient("api");
        foreach (var file in imageFiles)
        {
            try
            {
                using var res = await client.GetAsync($"api/files/{file.Id}/download");
                if (!res.IsSuccessStatusCode) continue;
                var bytes = await res.Content.ReadAsByteArrayAsync();
                var mime = string.IsNullOrWhiteSpace(file.ContentType) ? "image/png" : file.ContentType;
                _thumbnails[file.Id] = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
                await InvokeAsync(StateHasChanged);
            }
            catch { /* 缩略图加载失败时保留默认图标 */ }
        }
    }

    protected async Task OpenPreviewAsync(StoredFileDto file)
    {
        var kind = PreviewKind(file);
        if (string.IsNullOrEmpty(kind)) return;

        _previewFile = file;
        _previewKind = kind;
        _previewDataUrl = null;
        _previewText = "";
        _showPreview = true;

        if (kind == "image" && _thumbnails.TryGetValue(file.Id, out var cached))
        {
            _previewDataUrl = cached;
            return;
        }

        _loadingPreview = true;
        StateHasChanged();
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            using var res = await client.GetAsync($"api/files/{file.Id}/download");
            if (!res.IsSuccessStatusCode)
            {
                _ = Message.ErrorAsync($"预览加载失败：HTTP {(int)res.StatusCode}");
                return;
            }
            var bytes = await res.Content.ReadAsByteArrayAsync();
            if (kind == "text")
            {
                _previewText = System.Text.Encoding.UTF8.GetString(bytes);
            }
            else
            {
                var mime = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
                _previewDataUrl = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
                if (kind == "image")
                    _thumbnails[file.Id] = _previewDataUrl;
            }
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"预览加载失败：{ex.Message}");
        }
        finally
        {
            _loadingPreview = false;
        }
    }

    protected void ClosePreview()
    {
        _showPreview = false;
        _previewDataUrl = null;
        _previewText = "";
    }

    protected async Task OnSearchAsync()
    {
        _search ??= "";
        _pageIndex = 1;
        await LoadAsync();
    }

    protected async Task OnFileSelected(InputFileChangeEventArgs e)
    {
        var file = e.File;
        if (file is null) return;
        if (file.Size > MaxUploadBytes)
        {
            _ = Message.ErrorAsync($"文件过大（{FormatSize(file.Size)}），单文件上限 {_maxUploadSizeMb} MB。");
            return;
        }

        _uploading = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            await using var stream = file.OpenReadStream(MaxUploadBytes);
            using var content = new MultipartFormDataContent();
            var fileContent = new StreamContent(stream);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(file.ContentType ?? "application/octet-stream");
            content.Add(fileContent, "file", file.Name);

            using var response = await client.PostAsync("api/files/upload", content, CancellationToken.None);
            if (!response.IsSuccessStatusCode)
            {
                _ = Message.ErrorAsync(await response.ReadApiErrorAsync(CancellationToken.None));
                return;
            }
            _ = Message.SuccessAsync($"文件「{file.Name}」上传成功");
            _pageIndex = 1;
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"上传失败：{ex.Message}");
        }
        finally
        {
            _uploading = false;
        }
    }

    protected async Task DownloadAsync(Guid id, string name)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            using var response = await client.GetAsync($"api/files/{id}/download", CancellationToken.None);
            if (!response.IsSuccessStatusCode)
            {
                _ = Message.ErrorAsync(await response.ReadApiErrorAsync(CancellationToken.None));
                return;
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(CancellationToken.None);
            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            await JS.InvokeVoidAsync("sfAdmin.downloadFile", name, contentType, Convert.ToBase64String(bytes));
            _ = Message.SuccessAsync($"「{name}」已开始下载");
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"下载失败：{ex.Message}");
        }
    }

    protected async Task DeleteFileAsync(Guid id, string name)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.DeleteApiAsync($"api/files/{id}", CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync($"文件「{name}」已删除");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"删除失败：{ex.Message}");
        }
    }

    // ---- 展示辅助 ----

    /// <summary>按扩展名映射 AntDesign 图标。</summary>
    protected static string FileIcon(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".pdf" => IconType.Outline.FilePdf,
        ".doc" or ".docx" => IconType.Outline.FileWord,
        ".xls" or ".xlsx" => IconType.Outline.FileExcel,
        ".ppt" or ".pptx" => IconType.Outline.FilePpt,
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".svg" => IconType.Outline.FileImage,
        ".zip" or ".rar" or ".7z" => IconType.Outline.FileZip,
        ".txt" or ".md" or ".log" => IconType.Outline.FileText,
        ".cs" or ".js" or ".ts" or ".json" or ".html" or ".css" => IconType.Outline.Code,
        _ => IconType.Outline.File,
    };

    /// <summary>字节数人性化展示。</summary>
    protected static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        < 1024 * 1024 * 1024 => $"{bytes / 1024.0 / 1024.0:F1} MB",
        _ => $"{bytes / 1024.0 / 1024.0 / 1024.0:F1} GB",
    };

    protected sealed record FileConfigDto(int MaxUploadSizeMb);

    protected sealed class StoredFileDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public string StorageKey { get; set; } = "";
        public string ContentType { get; set; } = "";
        public long SizeBytes { get; set; }
        public string StorageProvider { get; set; } = "";
        public DateTimeOffset CreatedAtUtc { get; set; }
    }
}
