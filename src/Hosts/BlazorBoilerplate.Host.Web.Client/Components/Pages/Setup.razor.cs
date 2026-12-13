namespace BlazorBoilerplate.Host.Web.Client.Components.Pages;

/// <summary>系统安装页交互逻辑：校验 → 安装（进度轮询）→ 完成态。</summary>
public partial class Setup
{
    public sealed record ProviderOption(string Value, string Text);

    private string _phase = "form";
    private bool _testing;
    private bool _installing;
    private string _provider = "sqlite";
    private string _connectionString = "";
    private string _adminEmail = "";
    private string _password = "";
    private string _confirmPassword = "";
    private string? _testResult;
    private bool _testOk;
    private string? _error;
    private int _percent;
    private string _stage = "";

    private readonly List<ProviderOption> _providerItems =
    [
        new("sqlite", "SQLite（开发 / 演示，无需外部服务）"),
        new("postgresql", "PostgreSQL（推荐生产）"),
        new("mysql", "MySQL"),
        new("sqlserver", "SQL Server")
    ];

    private void GoDashboard() => Nav.NavigateTo("/", forceLoad: true);

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        try
        {
            var status = await SetupApi.GetStatusAsync();
            if (status is { Installed: true })
                Nav.NavigateTo("/", replace: true);
        }
        catch { /* API 不可用时保留向导 UI */ }
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;

    private async Task TestConnectionAsync()
    {
        _testing = true;
        _testResult = null;
        _error = null;
        try
        {
            var (ok, msg) = await SetupApi.TestConnectionAsync(_provider, _connectionString);
            _testOk = ok;
            _testResult = msg;
        }
        catch (Exception ex)
        {
            _testOk = false;
            _testResult = $"无法连接安装 API：{ex.Message}";
        }
        finally
        {
            _testing = false;
        }
    }

    private async Task InstallAsync()
    {
        _error = null;

        if (string.IsNullOrWhiteSpace(_adminEmail))
        {
            _error = "请填写管理员邮箱";
            return;
        }
        if (_password.Length < 6)
        {
            _error = "密码不能少于 6 位";
            return;
        }
        if (_password != _confirmPassword)
        {
            _error = "两次输入的密码不一致";
            return;
        }

        _installing = true;
        _phase = "installing";
        _percent = 0;
        _stage = "提交安装请求…";

        var installTask = SetupApi.CompleteAsync(_provider, _connectionString, _adminEmail, _password);
        while (!installTask.IsCompleted)
        {
            var progress = await SetupApi.GetProgressAsync();
            if (progress is not null && progress.Percent > _percent)
            {
                _percent = progress.Percent;
                _stage = progress.Stage;
            }
            StateHasChanged();
            await Task.Delay(400);
        }

        var (ok, msg) = await installTask;
        if (ok)
        {
            _percent = 100;
            _phase = "done";
        }
        else
        {
            _phase = "form";
            _error = string.IsNullOrEmpty(msg) ? "安装失败，请检查数据库配置后重试" : msg;
        }
        _installing = false;
    }
}
