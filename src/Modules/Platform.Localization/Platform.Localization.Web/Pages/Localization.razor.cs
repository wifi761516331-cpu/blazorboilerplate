using System.Security.Claims;
using AntDesign;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using BlazorBoilerplate.Abstractions;

namespace Platform.Localization.Web.Pages;

public partial class Localization
{
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;

    private ClaimsPrincipal? _user;
    private bool CanManage => _user.HasPermission("Localization.Manage");
    private bool CanImportExport => _user.HasPermission("Localization.ImportExport");

    private string _activeTab = "languages";
    private bool _loading;
    private bool _syncing;

    private LanguageItem[] _languages = [];
    private string[] _modules = [];

    // 词条列表状态
    private string _selectedCulture = "zh-CN";
    private string? _selectedModule;
    private string _keyword = "";
    private bool _onlyMissing;
    private int _page = 1;
    private int _pageSize = 10;
    private int _totalResources;
    private int _missingTotal;
    private bool _loadingResources;
    private string? _savingKey;
    private ResourceRow[] _resources = [];

    // 语言弹窗
    private bool _showLangModal;
    private bool _savingLang;
    private Guid? _editingLangId;
    private LanguageFormModel _langForm = new();

    // 新增词条弹窗
    private bool _showAddResourceModal;
    private bool _savingResource;
    private NewResourceFormModel _newResForm = new();

    // 导入弹窗
    private bool _showImportModal;
    private bool _importing;
    private ImportFormModel _importForm = new();

    private string DefaultLanguageLabel =>
        _languages.FirstOrDefault(l => l.IsDefault) is { } d ? $"{d.DisplayName} ({d.Culture})" : "-";

    private int BaselineResourceCount =>
        _languages.Length > 0 ? _languages.Max(l => l.BaselineCount) : 0;


    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
        await ReloadAllAsync();
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;

    private HttpClient CreateApiClient() => HttpClientFactory.CreateClient("api");

    private async Task ReloadAllAsync()
    {
        _loading = true;
        try
        {
            var http = CreateApiClient();
            // 两个请求并行发出，再分别 await 取值：
            // 不用 .Result（避免后续调整顺序时变成真死锁），也不用 Task.WhenAll 阻塞取值。
            var langsTask = http.GetDataAsync<LanguageItem[]>("api/localization/admin/languages");
            var modsTask = http.GetDataAsync<string[]>("api/localization/admin/modules");

            _languages = await langsTask ?? [];
            _modules = await modsTask ?? [];

            if (_languages.Length > 0 && !_languages.Any(l => string.Equals(l.Culture, _selectedCulture, StringComparison.OrdinalIgnoreCase)))
                _selectedCulture = _languages.FirstOrDefault(l => l.IsDefault)?.Culture ?? _languages[0].Culture;

            if (_activeTab == "resources")
                await LoadResourcesAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载多语言数据失败：{ex.Message}");
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task OnTabChangedAsync(string key)
    {
        _activeTab = key;
        if (key == "resources")
            await LoadResourcesAsync();
    }

    private async Task JumpToResourcesAsync(string culture)
    {
        _selectedCulture = culture;
        _page = 1;
        _activeTab = "resources";
        await LoadResourcesAsync();
    }

    private async Task LoadResourcesAsync()
    {
        if (string.IsNullOrWhiteSpace(_selectedCulture)) return;
        _loadingResources = true;
        try
        {
            var url = $"api/localization/admin/resources?culture={Uri.EscapeDataString(_selectedCulture)}&onlyMissing={_onlyMissing}&pageIndex={_page}&pageSize={_pageSize}";
            if (!string.IsNullOrWhiteSpace(_selectedModule))
                url += $"&moduleId={Uri.EscapeDataString(_selectedModule)}";
            if (!string.IsNullOrWhiteSpace(_keyword))
                url += $"&keyword={Uri.EscapeDataString(_keyword.Trim())}";

            var paged = await CreateApiClient().GetPagedAsync<ResourceItemResponse>(url);
            _totalResources = (int)paged.TotalCount;
            _missingTotal = _onlyMissing
                ? (int)paged.TotalCount
                : _languages.FirstOrDefault(l => string.Equals(l.Culture, _selectedCulture, StringComparison.OrdinalIgnoreCase)) is { } lang
                    ? Math.Max(0, lang.BaselineCount - lang.ResourceCount)
                    : 0;
            _resources = paged.Items.Select(i => new ResourceRow
            {
                Id = i.Id,
                Culture = i.Culture,
                ModuleId = i.ModuleId,
                ResourceName = i.ResourceName,
                ResourceValue = i.ResourceValue,
                EditValue = i.ResourceValue,
                ReferenceValue = i.ReferenceValue,
                IsFromModule = i.IsFromModule,
                IsTouched = i.IsTouched,
                IsMissing = i.IsMissing
            }).ToArray();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载词条失败：{ex.Message}");
        }
        finally
        {
            _loadingResources = false;
        }
    }

    private Task OnCultureChangedAsync(string value)
    {
        _selectedCulture = value;
        _page = 1;
        return LoadResourcesAsync();
    }

    private Task OnModuleChangedAsync(string? value)
    {
        _selectedModule = value;
        _page = 1;
        return LoadResourcesAsync();
    }

    private Task OnOnlyMissingChangedAsync(bool value)
    {
        _onlyMissing = value;
        _page = 1;
        return LoadResourcesAsync();
    }

    private Task SearchResourcesAsync()
    {
        _page = 1;
        return LoadResourcesAsync();
    }

    private Task OnPageChangedAsync(PaginationEventArgs args)
    {
        _page = args.Page;
        _pageSize = args.PageSize;
        return LoadResourcesAsync();
    }

    private Task OnPageSizeChangedAsync(PaginationEventArgs args)
    {
        _page = 1;
        _pageSize = args.PageSize;
        return LoadResourcesAsync();
    }

    // ---------- 语言 CRUD ----------

    private async Task OpenCreateLanguage()
    {
        _editingLangId = null;
        _langForm = new LanguageFormModel
        {
            DisplayOrder = (_languages.Length > 0 ? _languages.Max(l => l.DisplayOrder) : 0) + 1,
            Published = true
        };
        // 文化下拉数据量大且仅此弹层使用：先加载再展示（EnsureCulturesLoadedAsync 幂等，已加载则跳过）
        await EnsureCulturesLoadedAsync();
        _showLangModal = true;
    }

    private void OpenEditLanguage(LanguageItem item)
    {
        _editingLangId = item.Id;
        _langForm = new LanguageFormModel
        {
            Culture = item.Culture,
            Name = item.Name,
            DisplayName = item.DisplayName,
            UniqueSeoCode = item.UniqueSeoCode,
            FlagCode = item.FlagCode,
            Rtl = item.Rtl,
            IsDefault = item.IsDefault,
            Published = item.Published,
            DisplayOrder = item.DisplayOrder
        };
        _showLangModal = true;
    }

    // ---------- 全部国家与地区文化下拉 ----------

    private CultureOption[] _cultures = [];
    private string? _pickedCulture;

    private sealed class CultureOption
    {
        public string Culture { get; set; } = "";
        public string Name { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string UniqueSeoCode { get; set; } = "";
        public string FlagCode { get; set; } = "";
        public bool Rtl { get; set; }
        public string Label => $"{DisplayName} · {Name} ({Culture})";
    }

    private async Task EnsureCulturesLoadedAsync()
    {
        if (_cultures.Length > 0) return;
        try
        {
            _cultures = await CreateApiClient().GetDataAsync<CultureOption[]>("api/localization/admin/cultures") ?? [];
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载文化列表失败：{ex.Message}");
        }
    }

    private void OnCulturePicked(string? value)
    {
        _pickedCulture = value;
        var c = _cultures.FirstOrDefault(x => string.Equals(x.Culture, value, StringComparison.OrdinalIgnoreCase));
        if (c is null) return;
        _langForm.Culture = c.Culture;
        _langForm.Name = c.Name;
        _langForm.DisplayName = c.DisplayName;
        _langForm.UniqueSeoCode = c.UniqueSeoCode;
        _langForm.FlagCode = c.FlagCode;
        _langForm.Rtl = c.Rtl;
    }

    private async Task SaveLanguageAsync()
    {
        if (string.IsNullOrWhiteSpace(_langForm.Culture) || string.IsNullOrWhiteSpace(_langForm.DisplayName))
        {
            _ = Message.WarningAsync("请填写文化代码与本地展示名");
            return;
        }

        _savingLang = true;
        try
        {
            var http = CreateApiClient();
            var result = _editingLangId is null
                ? await http.PostApiAsync("api/localization/admin/languages", _langForm)
                : await http.PutApiAsync($"api/localization/admin/languages/{_editingLangId}", _langForm);

            if (result.Success)
            {
                _showLangModal = false;
                _ = Message.SuccessAsync(_editingLangId is null ? "语言已创建" : "语言已更新");
                await Task.WhenAll(ReloadAllAsync(), L.RefreshBundleAsync());
            }
            else
            {
                _ = Message.ErrorAsync(result.Message);
            }
        }
        finally
        {
            _savingLang = false;
        }
    }

    private async Task TogglePublishedAsync(LanguageItem item, bool published)
    {
        var req = new LanguageFormModel
        {
            Culture = item.Culture,
            Name = item.Name,
            DisplayName = item.DisplayName,
            UniqueSeoCode = item.UniqueSeoCode,
            FlagCode = item.FlagCode,
            Rtl = item.Rtl,
            IsDefault = item.IsDefault,
            Published = published,
            DisplayOrder = item.DisplayOrder
        };
        var result = await CreateApiClient().PutApiAsync($"api/localization/admin/languages/{item.Id}", req);
        if (result.Success)
        {
            _ = Message.SuccessAsync(published ? $"已启用 {item.DisplayName}" : $"已禁用 {item.DisplayName}");
            await ReloadAllAsync();
        }
        else
        {
            _ = Message.ErrorAsync(result.Message);
            await ReloadAllAsync();
        }
    }

    private async Task SetDefaultAsync(LanguageItem item)
    {
        var req = new LanguageFormModel
        {
            Culture = item.Culture,
            Name = item.Name,
            DisplayName = item.DisplayName,
            UniqueSeoCode = item.UniqueSeoCode,
            FlagCode = item.FlagCode,
            Rtl = item.Rtl,
            IsDefault = true,
            Published = true,
            DisplayOrder = item.DisplayOrder
        };
        var result = await CreateApiClient().PutApiAsync($"api/localization/admin/languages/{item.Id}", req);
        if (result.Success)
        {
            _ = Message.SuccessAsync($"已将「{item.DisplayName}」设为默认语言");
            await ReloadAllAsync();
        }
        else
        {
            _ = Message.ErrorAsync(result.Message);
        }
    }

    private async Task DeleteLanguageAsync(LanguageItem item)
    {
        var result = await CreateApiClient().DeleteApiAsync($"api/localization/admin/languages/{item.Id}");
        if (result.Success)
        {
            _ = Message.SuccessAsync($"已删除语言「{item.DisplayName}」");
            await ReloadAllAsync();
        }
        else
        {
            _ = Message.ErrorAsync(result.Message);
        }
    }

    // ---------- 词条 CRUD / 同步 / 导入导出 ----------

    private async Task SyncBuiltInAsync()
    {
        _syncing = true;
        try
        {
            var result = await CreateApiClient().PostApiAsync("api/localization/admin/resources/sync");
            if (result.Success)
            {
                _ = Message.SuccessAsync(string.IsNullOrWhiteSpace(result.Message) ? "内置词条同步完成" : result.Message);
                await ReloadAllAsync();
            }
            else
            {
                _ = Message.ErrorAsync(result.Message);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private async Task SaveResourceRowAsync(ResourceRow row)
    {
        _savingKey = row.ResourceName;
        try
        {
            var payload = new
            {
                culture = _selectedCulture,
                items = new[]
                {
                    new { moduleId = row.ModuleId, resourceName = row.ResourceName, resourceValue = row.EditValue }
                }
            };
            var result = await CreateApiClient().PutApiAsync("api/localization/admin/resources", payload);
            if (result.Success)
            {
                row.ResourceValue = row.EditValue;
                row.IsTouched = true;
                row.IsMissing = string.IsNullOrWhiteSpace(row.EditValue);
                _ = Message.SuccessAsync($"已保存词条 {row.ResourceName}");
                _ = L.RefreshBundleAsync();
            }
            else
            {
                _ = Message.ErrorAsync(result.Message);
            }
        }
        finally
        {
            _savingKey = null;
        }
    }

    private async Task ResetResourceRowAsync(ResourceRow row)
    {
        var result = await CreateApiClient().PostApiAsync("api/localization/admin/resources/reset",
            new { culture = _selectedCulture, resourceName = row.ResourceName });
        if (result.Success)
        {
            _ = Message.SuccessAsync($"已重置词条 {row.ResourceName}");
            await LoadResourcesAsync();
        }
        else
        {
            _ = Message.ErrorAsync(result.Message);
        }
    }

    private async Task DeleteResourceRowAsync(ResourceRow row)
    {
        if (row.Id is null) return;
        var result = await CreateApiClient().DeleteApiAsync($"api/localization/admin/resources/{row.Id}");
        if (result.Success)
        {
            _ = Message.SuccessAsync($"已删除词条 {row.ResourceName}");
            await LoadResourcesAsync();
        }
        else
        {
            _ = Message.ErrorAsync(result.Message);
        }
    }

    private void OpenAddResource()
    {
        _newResForm = new NewResourceFormModel { ModuleId = _selectedModule ?? "core" };
        _showAddResourceModal = true;
    }

    private async Task CreateResourceAsync()
    {
        if (string.IsNullOrWhiteSpace(_newResForm.ResourceName))
        {
            _ = Message.WarningAsync("请输入资源键");
            return;
        }

        _savingResource = true;
        try
        {
            var payload = new
            {
                culture = _selectedCulture,
                items = new[]
                {
                    new
                    {
                        moduleId = string.IsNullOrWhiteSpace(_newResForm.ModuleId) ? "core" : _newResForm.ModuleId.Trim(),
                        resourceName = _newResForm.ResourceName.Trim(),
                        resourceValue = _newResForm.ResourceValue ?? ""
                    }
                }
            };
            var result = await CreateApiClient().PutApiAsync("api/localization/admin/resources", payload);
            if (result.Success)
            {
                _showAddResourceModal = false;
                _ = Message.SuccessAsync("词条已添加");
                await ReloadAllAsync();
            }
            else
            {
                _ = Message.ErrorAsync(result.Message);
            }
        }
        finally
        {
            _savingResource = false;
        }
    }

    private void OpenImportModal()
    {
        _importForm = new ImportFormModel { Format = "json", OverwriteTouched = false, Content = "" };
        _showImportModal = true;
    }

    private async Task OnImportFileSelectedAsync(InputFileChangeEventArgs e)
    {
        var file = e.File;
        if (file is null) return;
        if (file.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            _importForm.Format = "xml";
        else if (file.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            _importForm.Format = "json";

        using var reader = new StreamReader(file.OpenReadStream(maxAllowedSize: 10 * 1024 * 1024));
        _importForm.Content = await reader.ReadToEndAsync();
    }

    private async Task ImportResourcesAsync()
    {
        if (string.IsNullOrWhiteSpace(_importForm.Content))
        {
            _ = Message.WarningAsync("请上传文件或粘贴资源内容");
            return;
        }

        _importing = true;
        try
        {
            var payload = new
            {
                culture = _selectedCulture,
                moduleId = _selectedModule,
                format = _importForm.Format,
                content = _importForm.Content,
                overwriteTouched = _importForm.OverwriteTouched
            };
            var result = await CreateApiClient().PostApiAsync("api/localization/admin/resources/import", payload);
            if (result.Success)
            {
                _showImportModal = false;
                _ = Message.SuccessAsync(string.IsNullOrWhiteSpace(result.Message) ? "导入成功" : result.Message);
                await ReloadAllAsync();
            }
            else
            {
                _ = Message.ErrorAsync(result.Message);
            }
        }
        finally
        {
            _importing = false;
        }
    }

    private void ExportResources(string format)
    {
        var url = $"/api/localization/admin/resources/export?culture={Uri.EscapeDataString(_selectedCulture)}&format={format}";
        if (!string.IsNullOrWhiteSpace(_selectedModule))
            url += $"&moduleId={Uri.EscapeDataString(_selectedModule)}";
        Nav.NavigateTo(url, forceLoad: true);
    }

    // ---------- DTOs / ViewModels ----------

    private sealed class LanguageItem
    {
        public Guid Id { get; set; }
        public string Culture { get; set; } = "";
        public string Name { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string UniqueSeoCode { get; set; } = "";
        public string FlagCode { get; set; } = "";
        public bool Rtl { get; set; }
        public bool IsDefault { get; set; }
        public bool Published { get; set; }
        public int DisplayOrder { get; set; }
        public int ResourceCount { get; set; }
        public int TouchedCount { get; set; }
        public int BaselineCount { get; set; }
    }

    private sealed class ResourceItemResponse
    {
        public Guid? Id { get; set; }
        public string Culture { get; set; } = "";
        public string ModuleId { get; set; } = "";
        public string ResourceName { get; set; } = "";
        public string ResourceValue { get; set; } = "";
        public string? ReferenceValue { get; set; }
        public bool IsFromModule { get; set; }
        public bool IsTouched { get; set; }
        public bool IsMissing { get; set; }
    }

    private sealed class ResourceRow
    {
        public Guid? Id { get; set; }
        public string Culture { get; set; } = "";
        public string ModuleId { get; set; } = "";
        public string ResourceName { get; set; } = "";
        public string ResourceValue { get; set; } = "";
        public string EditValue { get; set; } = "";
        public string? ReferenceValue { get; set; }
        public bool IsFromModule { get; set; }
        public bool IsTouched { get; set; }
        public bool IsMissing { get; set; }
        public bool IsDirty => !string.Equals(ResourceValue, EditValue, StringComparison.Ordinal);
    }

    private sealed class LanguageFormModel
    {
        public string Culture { get; set; } = "";
        public string Name { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string UniqueSeoCode { get; set; } = "";
        public string FlagCode { get; set; } = "";
        public bool Rtl { get; set; }
        public bool IsDefault { get; set; }
        public bool Published { get; set; } = true;
        public int DisplayOrder { get; set; } = 10;
    }

    private sealed class NewResourceFormModel
    {
        public string ModuleId { get; set; } = "core";
        public string ResourceName { get; set; } = "";
        public string ResourceValue { get; set; } = "";
    }

    private sealed class ImportFormModel
    {
        public string Format { get; set; } = "json";
        public bool OverwriteTouched { get; set; }
        public string Content { get; set; } = "";
    }
}

