using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace BlazorBoilerplate.Core;

/// <summary>
/// 稳定的请求参数摘要：用于缓存 Key 与幂等 RequestHash。
/// 按属性名排序、忽略敏感字段、限制深度与集合长度，不依赖 JSON 序列化配置。
/// </summary>
internal static class RequestFingerprint
{
    private static readonly HashSet<string> SensitiveNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "pwd", "token", "secret", "credential", "authorization", "apikey", "privatekey"
    };

    public static string Build(object? request)
    {
        if (request is null)
            return "null";

        var builder = new StringBuilder();
        Append(builder, request, 0);
        return builder.ToString();
    }

    private static void Append(StringBuilder builder, object? value, int depth)
    {
        if (value is null)
        {
            builder.Append("null");
            return;
        }

        if (depth > 2)
        {
            builder.Append("<depth>");
            return;
        }

        switch (value)
        {
            case string text:
                builder.Append('"').Append(text).Append('"');
                return;
            case bool boolean:
                builder.Append(boolean ? "true" : "false");
                return;
            case Guid guid:
                builder.Append(guid.ToString("N"));
                return;
            case DateTimeOffset dto:
                builder.Append(dto.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                return;
            case DateTime dateTime:
                builder.Append(dateTime.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                return;
            case Enum enumeration:
                builder.Append(enumeration);
                return;
            case IFormattable formattable:
                builder.Append(formattable.ToString(null, CultureInfo.InvariantCulture));
                return;
        }

        var type = value.GetType();
        if (type.IsPrimitive || type.IsValueType)
        {
            builder.Append(value);
            return;
        }

        if (value is IEnumerable enumerable)
        {
            builder.Append('[');
            var index = 0;
            foreach (var item in enumerable)
            {
                if (index++ >= 20)
                {
                    builder.Append("...");
                    break;
                }
                if (index > 1)
                    builder.Append(',');
                Append(builder, item, depth + 1);
            }
            builder.Append(']');
            return;
        }

        builder.Append(type.FullName ?? type.Name).Append('{');
        var first = true;
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                     .OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (IsSensitive(property.Name))
                continue;

            object? propertyValue;
            try
            {
                propertyValue = property.GetValue(value);
            }
            catch
            {
                continue;
            }

            if (!first)
                builder.Append(',');
            first = false;
            builder.Append(property.Name).Append('=');
            Append(builder, propertyValue, depth + 1);
        }
        builder.Append('}');
    }

    private static bool IsSensitive(string name) =>
        SensitiveNames.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase));
}
