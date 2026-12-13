using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.JSInterop;
using BlazorBoilerplate.Host.Web.Client;
using BlazorBoilerplate.Host.Web.Client.Auth;
using BlazorBoilerplate.Host.Web.Client.Components;
using BlazorBoilerplate.Host.Web.Client.Components.Layout;
using BlazorBoilerplate.Host.Web.Client.Components.GlobalHeader;
using BlazorBoilerplate.Host.Web.Client.Components.Slots;
using BlazorBoilerplate.Host.Web.Client.Services;
using AntDesign;
using AntDesign.ProLayout;
using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;
using Microsoft.AspNetCore.Components;

namespace BlazorBoilerplate.Host.Web.Client.Components.Slots;

public partial class Slot
{
    private static readonly ConcurrentDictionary<Type, HashSet<string>> ParameterNameCache = new();
    private ClaimsPrincipal _user = new(new ClaimsIdentity());

    /// <summary>插槽名称（推荐使用 <see cref="KnownSlots"/> 常量）。</summary>
    [Parameter, EditorRequired]
    public string Name { get; set; } = "";

    /// <summary>传递给插槽内所有部件的模型数据（经级联 <see cref="SlotContext"/> 接收）。</summary>
    [Parameter]
    public object? Model { get; set; }

    /// <summary>传递给部件的可选参数字典（自动按目标组件声明的 [Parameter] 白名单过滤，避免未知参数异常）。</summary>
    [Parameter]
    public IDictionary<string, object>? Parameters { get; set; }

    /// <summary>宿主默认内容：支持被 Prepend / Append / Replace 部件前置、追加或替换。</summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    /// <summary>禁用本插槽的可视化预览徽标（如不可见的样式注入区）。</summary>
    [Parameter]
    public bool PreviewDisabled { get; set; }

    private bool IsPreviewDisabled =>
        PreviewDisabled || string.Equals(Name, KnownSlots.LayoutStyles, StringComparison.Ordinal);

    protected override async Task OnInitializedAsync()
    {
        Frontend.Changed += OnStateChanged;
        SlotState.Changed += OnStateChanged;
        try
        {
            _user = (await AuthState.GetAuthenticationStateAsync()).User;
        }
        catch { /* 匿名或预渲染阶段忽略 */ }
    }

    private List<UiSlotEntry> ResolveActiveEntries()
    {
        var raw = Frontend.GetSlotEntries(Name);
        if (raw.Count == 0)
            return [];

        return raw
            .Where(e => SlotState.IsEnabled(e.EffectiveKey))
            .Where(e => string.IsNullOrWhiteSpace(e.RequiredPermission) ||
                        (_user.Identity?.IsAuthenticated == true && _user.HasPermission(e.RequiredPermission)))
            .OrderBy(e => SlotState.GetEffectiveOrder(e.EffectiveKey, e.Order))
            .ToList();
    }

    private RenderFragment RenderWidget(UiSlotEntry entry) => builder =>
    {
        var ctx = new SlotContext(Name, entry.EffectiveKey, Model);
        var matchedParams = FilterParameters(entry.ComponentType, Parameters);

        builder.OpenComponent<ErrorBoundary>(0);
        builder.SetKey(entry.EffectiveKey);
        builder.AddAttribute(1, "ChildContent", (RenderFragment)(b =>
        {
            b.OpenComponent<CascadingValue<SlotContext>>(0);
            b.AddAttribute(1, "Value", ctx);
            b.AddAttribute(2, "IsFixed", false);
            b.AddAttribute(3, "ChildContent", (RenderFragment)(inner =>
            {
                if (matchedParams is { Count: > 0 })
                {
                    inner.OpenComponent<DynamicComponent>(0);
                    inner.AddAttribute(1, "Type", entry.ComponentType);
                    inner.AddAttribute(2, "Parameters", matchedParams);
                    inner.CloseComponent();
                }
                else
                {
                    inner.OpenComponent<DynamicComponent>(3);
                    inner.AddAttribute(4, "Type", entry.ComponentType);
                    inner.CloseComponent();
                }
            }));
            b.CloseComponent();
        }));
        builder.AddAttribute(4, "ErrorContent", (RenderFragment<Exception>)(ex => b =>
        {
            b.OpenElement(0, "span");
            b.AddAttribute(1, "class", "sf-slot-error");
            b.AddAttribute(2, "title", ex.Message);
            b.AddContent(3, $"[{entry.DisplayName ?? entry.ComponentType.Name} 渲染异常]");
            b.CloseElement();
        }));
        builder.CloseComponent();
    };

    private static IDictionary<string, object>? FilterParameters(Type componentType, IDictionary<string, object>? source)
    {
        if (source is null || source.Count == 0)
            return null;

        var declared = ParameterNameCache.GetOrAdd(componentType, static t =>
            t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
             .Where(p => p.IsDefined(typeof(ParameterAttribute), inherit: true))
             .Select(p => p.Name)
             .ToHashSet(StringComparer.Ordinal));

        if (declared.Count == 0)
            return null;

        Dictionary<string, object>? filtered = null;
        foreach (var kv in source)
        {
            if (declared.Contains(kv.Key))
            {
                filtered ??= new Dictionary<string, object>(StringComparer.Ordinal);
                filtered[kv.Key] = kv.Value;
            }
        }
        return filtered;
    }

    private void OnStateChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        Frontend.Changed -= OnStateChanged;
        SlotState.Changed -= OnStateChanged;
    }
}
