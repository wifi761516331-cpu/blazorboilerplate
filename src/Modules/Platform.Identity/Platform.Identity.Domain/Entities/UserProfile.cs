using BlazorBoilerplate.Core;
namespace Platform.Identity.Domain;

/// <summary>用户扩展资料与安全配置实体（与 User 1:1 关联，由 EF Core 直接映射）。</summary>
public sealed class UserProfile : IAuditableEntity
{
    /// <summary>创建时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }

    private UserProfile() { }

    public Guid UserId { get; private set; }
    public string AvatarUrl { get; private set; } = "";
    public string Signature { get; private set; } = "";
    public string Country { get; private set; } = "China";
    public string Address { get; private set; } = "";
    public string Phone { get; private set; } = "";
    public string BackupEmail { get; private set; } = "";
    public string SecurityQuestion { get; private set; } = "";
    public string SecurityAnswerHash { get; private set; } = "";
    public bool MfaEnabled { get; private set; }
    public string MfaSecret { get; private set; } = "";
    public string ExternalBindingsJson { get; private set; } = "{}";
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static UserProfile Create(Guid userId) => new()
    {
        UserId = userId,
        Country = "China",
        ExternalBindingsJson = "{}",
        UpdatedAtUtc = DateTime.UtcNow
    };

    public void UpdateBasic(string? signature, string? country, string? address, string? phone)
    {
        Signature = (signature ?? "").Trim();
        Country = string.IsNullOrWhiteSpace(country) ? "China" : country.Trim();
        Address = (address ?? "").Trim();
        Phone = (phone ?? "").Trim();
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void SetAvatar(string avatarUrl)
    {
        AvatarUrl = (avatarUrl ?? "").Trim();
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void UpdateSecurity(
        string? phone,
        string? backupEmail,
        string? securityQuestion,
        string? securityAnswerHash,
        bool? mfaEnabled,
        Func<string> secretGenerator)
    {
        if (phone is not null)
            Phone = phone.Trim();
        if (backupEmail is not null)
            BackupEmail = backupEmail.Trim();
        if (securityQuestion is not null)
        {
            SecurityQuestion = securityQuestion.Trim();
            if (!string.IsNullOrWhiteSpace(securityAnswerHash))
                SecurityAnswerHash = securityAnswerHash;
        }
        if (mfaEnabled.HasValue)
        {
            MfaEnabled = mfaEnabled.Value;
            if (MfaEnabled && string.IsNullOrWhiteSpace(MfaSecret))
                MfaSecret = secretGenerator();
        }
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void SetExternalBindingsJson(string json)
    {
        ExternalBindingsJson = string.IsNullOrWhiteSpace(json) ? "{}" : json;
        UpdatedAtUtc = DateTime.UtcNow;
    }
}

