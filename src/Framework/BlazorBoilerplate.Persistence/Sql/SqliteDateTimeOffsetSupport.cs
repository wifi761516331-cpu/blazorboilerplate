using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// SQLite 不支持对 DateTimeOffset 直接 ORDER BY（EF Core 会抛 NotSupportedException）。
/// 这里在模型层统一把 DateTimeOffset 以 ISO-8601 字符串存取（UTC，"O" 格式），
/// 使字符串排序等价于时间排序；业务侧仍完全使用 DateTimeOffset。
/// </summary>
public static class SqliteDateTimeOffsetSupport
{
    private static readonly ValueConverter<DateTimeOffset, string> Converter = new(
        v => v.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        v => DateTimeOffset.Parse(v, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind));

    private static readonly ValueConverter<DateTimeOffset?, string?> NullableConverter = new(
        v => v == null ? null : v.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        v => v == null ? null : DateTimeOffset.Parse(v, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind));

    public static void Apply(ModelBuilder modelBuilder, bool isSqlite)
    {
        if (!isSqlite)
            return;

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTimeOffset))
                    property.SetValueConverter(Converter);
                else if (property.ClrType == typeof(DateTimeOffset?))
                    property.SetValueConverter(NullableConverter);
            }
        }
    }
}
