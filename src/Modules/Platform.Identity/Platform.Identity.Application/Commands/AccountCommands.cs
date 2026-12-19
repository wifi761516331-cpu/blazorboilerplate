using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Platform.Identity.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.FileStorage;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Application;

/// <summary>外部第三方账号绑定条目。</summary>
public sealed record ExternalBindingItem(string Provider, string AccountName, DateTime BoundAtUtc);

/// <summary>账号安全设置更新结果。</summary>
public sealed record AccountSecurityResult(bool MfaEnabled, string MfaSecret);

/// <summary>命令：更新当前用户的基本资料。</summary>
public sealed record UpdateAccountProfileCommand(
    Guid UserId,
    string DisplayName,
    string? Signature,
    string? Country,
    string? Address,
    string? Phone) : ICommand<string>;

/// <summary>更新个人资料处理器。</summary>
public sealed class UpdateAccountProfileHandler(IIdentityDbContext db)
    : ICommandHandler<UpdateAccountProfileCommand, string>
{
    public async Task<string> HandleAsync(UpdateAccountProfileCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.DisplayName))
            throw new DomainRuleException("显示名不能为空");

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == command.UserId, ct)
            ?? throw new DomainRuleException("用户不存在");

        user.Update(command.DisplayName.Trim(), user.IsActive);

        var profile = await AccountProfileHelper.GetOrAddProfileAsync(db, user.Id, ct);
        profile.UpdateBasic(command.Signature, command.Country, command.Address, command.Phone);
        await db.SaveChangesAsync(ct);

        return user.DisplayName;
    }
}

/// <summary>命令：上传并保存当前用户头像文件，同时更新头像 URL。</summary>
public sealed record UploadAccountAvatarCommand(Guid UserId, string FileName, Stream Content) : ICommand<string>;

/// <summary>上传个人头像处理器（经平台 IFileStore 保存字节并持久化 URL）。</summary>
public sealed class UploadAccountAvatarHandler(IIdentityDbContext db, IFileStore store)
    : ICommandHandler<UploadAccountAvatarCommand, string>
{
    public async Task<string> HandleAsync(UploadAccountAvatarCommand command, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(command.FileName);
        if (string.IsNullOrEmpty(ext) || !FileConventions.Avatar.ContentTypes.TryGetValue(ext, out var contentType))
            throw new DomainRuleException("仅支持 PNG / JPG / WEBP / SVG 图片格式");

        var profile = await AccountProfileHelper.GetOrAddProfileAsync(db, command.UserId, ct);
        var previousUrl = profile.AvatarUrl;
        var provider = store.DefaultProvider;
        var key = FileConventions.Avatar.BuildKey(provider, command.UserId, ext);
        var externalFile = new ExternalFileDescriptor(
            FileConventions.Avatar.FileRecordId(command.UserId), "avatar",
            $"用户头像-{command.UserId:N}{ext}", command.UserId.ToString("N"));
        var saved = await store.UploadAsync($"avatar{ext}", contentType, command.Content,
            key: key, provider: provider, externalFile: externalFile, ct: ct);

        var avatarUrl = FileConventions.Avatar.BuildUrl(saved);
        profile.SetAvatar(avatarUrl);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // 提交失败时补偿删除新字节；键未变化则说明覆盖了旧头像，保留原文件。
            if (!string.Equals(saved.Key, FileConventions.Avatar.KeyFromUrl(previousUrl), StringComparison.OrdinalIgnoreCase))
                await store.DeleteAsync(saved, ct);
            throw;
        }

        // 上传时传入的外部文件描述会让已安装的文件模块写入 StoredFile 元数据；未安装则只保留字节与 URL。
        // 提交成功后再清理旧头像，避免先删后写导致用户头像丢失。
        await FileConventions.Avatar.DeletePreviousAsync(store, previousUrl, command.UserId, saved.Key, ct);
        return avatarUrl;
    }
}

/// <summary>命令：更新当前用户的头像 URL。</summary>
public sealed record UpdateAccountAvatarCommand(Guid UserId, string AvatarUrl) : ICommand;

/// <summary>更新个人头像处理器。</summary>
public sealed class UpdateAccountAvatarHandler(IIdentityDbContext db)
    : ICommandHandler<UpdateAccountAvatarCommand>
{
    public async Task HandleAsync(UpdateAccountAvatarCommand command, CancellationToken ct = default)
    {
        var profile = await AccountProfileHelper.GetOrAddProfileAsync(db, command.UserId, ct);
        profile.SetAvatar(command.AvatarUrl);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>命令：校验旧密码并修改当前用户密码。</summary>
public sealed record ChangeAccountPasswordCommand(
    Guid UserId,
    string CurrentPassword,
    string NewPassword) : ICommand;

/// <summary>修改个人密码处理器。</summary>
public sealed class ChangeAccountPasswordHandler(IIdentityDbContext db, ISettingsService settings)
    : ICommandHandler<ChangeAccountPasswordCommand>
{
    public async Task HandleAsync(ChangeAccountPasswordCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.CurrentPassword) || string.IsNullOrWhiteSpace(command.NewPassword))
            throw new DomainRuleException("原密码和新密码不能为空");
        var minPasswordLength = await settings.GetIntAsync("identity.passwordMinLength", 6, 4, 64, ct);
        if (command.NewPassword.Length < minPasswordLength)
            throw new DomainRuleException($"新密码长度不能少于 {minPasswordLength} 位");

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == command.UserId, ct)
            ?? throw new DomainRuleException("用户不存在");

        if (!PasswordHasher.Verify(command.CurrentPassword, user.PasswordHash))
            throw new DomainRuleException("当前密码不正确");

        user.ResetPassword(PasswordHasher.Hash(command.NewPassword));
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>命令：更新当前用户的密保手机 / 密保问题 / 备用邮箱 / MFA 开关。</summary>
public sealed record UpdateAccountSecurityCommand(
    Guid UserId,
    string? Phone,
    string? BackupEmail,
    string? SecurityQuestion,
    string? SecurityAnswer,
    bool? MfaEnabled) : ICommand<AccountSecurityResult>;

/// <summary>更新个人安全设置处理器。</summary>
public sealed class UpdateAccountSecurityHandler(IIdentityDbContext db)
    : ICommandHandler<UpdateAccountSecurityCommand, AccountSecurityResult>
{
    public async Task<AccountSecurityResult> HandleAsync(UpdateAccountSecurityCommand command, CancellationToken ct = default)
    {
        var profile = await AccountProfileHelper.GetOrAddProfileAsync(db, command.UserId, ct);
        var answerHash = string.IsNullOrWhiteSpace(command.SecurityAnswer)
            ? null
            : PasswordHasher.Hash(command.SecurityAnswer.Trim());
        profile.UpdateSecurity(
            command.Phone,
            command.BackupEmail,
            command.SecurityQuestion,
            answerHash,
            command.MfaEnabled,
            AccountProfileHelper.GenerateBase32Secret);

        await db.SaveChangesAsync(ct);
        return new AccountSecurityResult(profile.MfaEnabled, profile.MfaEnabled ? profile.MfaSecret : "");
    }
}

/// <summary>命令：绑定第三方账号（钉钉 / 企业微信 / GitHub）。</summary>
public sealed record BindExternalAccountCommand(
    Guid UserId,
    string Provider,
    string AccountName) : ICommand<ExternalBindingItem>;

/// <summary>绑定第三方账号处理器。</summary>
public sealed class BindExternalAccountHandler(IIdentityDbContext db)
    : ICommandHandler<BindExternalAccountCommand, ExternalBindingItem>
{
    private static readonly HashSet<string> AllowedProviders = new(StringComparer.OrdinalIgnoreCase)
    {
        "dingding", "wechat", "github"
    };

    public async Task<ExternalBindingItem> HandleAsync(BindExternalAccountCommand command, CancellationToken ct = default)
    {
        var key = (command.Provider ?? "").Trim().ToLowerInvariant();
        if (!AllowedProviders.Contains(key))
            throw new DomainRuleException($"不支持的第三方绑定平台：{command.Provider}");
        if (string.IsNullOrWhiteSpace(command.AccountName))
            throw new DomainRuleException("请输入要绑定的账号标识");

        var profile = await AccountProfileHelper.GetOrAddProfileAsync(db, command.UserId, ct);
        var map = AccountProfileHelper.ParseBindings(profile.ExternalBindingsJson);
        var item = new ExternalBindingItem(key, command.AccountName.Trim(), DateTime.UtcNow);
        map[key] = item;
        profile.SetExternalBindingsJson(AccountProfileHelper.SerializeBindings(map));
        await db.SaveChangesAsync(ct);
        return item;
    }
}

/// <summary>命令：解绑第三方账号。</summary>
public sealed record UnbindExternalAccountCommand(Guid UserId, string Provider) : ICommand;

/// <summary>解绑第三方账号处理器。</summary>
public sealed class UnbindExternalAccountHandler(IIdentityDbContext db)
    : ICommandHandler<UnbindExternalAccountCommand>
{
    public async Task HandleAsync(UnbindExternalAccountCommand command, CancellationToken ct = default)
    {
        var key = (command.Provider ?? "").Trim().ToLowerInvariant();
        var profile = await AccountProfileHelper.GetOrAddProfileAsync(db, command.UserId, ct);
        var map = AccountProfileHelper.ParseBindings(profile.ExternalBindingsJson);
        map.Remove(key);
        profile.SetExternalBindingsJson(AccountProfileHelper.SerializeBindings(map));
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>个人资料读写共用辅助方法。</summary>
internal static class AccountProfileHelper
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<UserProfile> GetOrAddProfileAsync(IIdentityDbContext db, Guid userId, CancellationToken ct)
    {
        var profile = await db.UserProfiles.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            profile = UserProfile.Create(userId);
            db.UserProfiles.Add(profile);
        }
        return profile;
    }

    public static Dictionary<string, ExternalBindingItem> ParseBindings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new(StringComparer.OrdinalIgnoreCase);
        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, ExternalBindingItem>>(json, JsonOptions);
            return raw is null
                ? new(StringComparer.OrdinalIgnoreCase)
                : new(raw, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static string SerializeBindings(Dictionary<string, ExternalBindingItem> map) =>
        JsonSerializer.Serialize(map, JsonOptions);

    public static string GenerateBase32Secret()
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        Span<char> chars = stackalloc char[16];
        for (var i = 0; i < 16; i++)
            chars[i] = alphabet[bytes[i] % alphabet.Length];
        return new string(chars);
    }
}
