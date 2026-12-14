using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace BnbEmu.Server.Gm;

/// <summary>
/// GM 控制台 JSON（对照原 gm/GmJson.kt 的接口形态）。
/// 原版为避免新依赖手写极简 JSON；.NET 版直接用标准库 System.Text.Json，
/// 但对外形状保持一致：请求体解析为扁平 Dictionary（字符串/数字/布尔/null/嵌套对象数组），
/// 响应序列化 Map/List/标量，数字整数走 long、小数走 double，中文原文输出不转义。
/// 解析失败统一抛 <see cref="ArgumentException"/>，由 HTTP 层映射为 400（与原版一致）。
/// </summary>
public static class GmJson
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        // 与原版一致：中文等非 ASCII 原文输出（响应体为 UTF-8），不写 \uXXXX。
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>解析请求体 JSON 对象；空串返回空表，根节点非对象抛 <see cref="ArgumentException"/>。</summary>
    public static Dictionary<string, object?> ParseObject(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return new Dictionary<string, object?>();
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(trimmed);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"JSON 解析失败：{ex.Message}", ex);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("请求体必须是 JSON 对象");
            }

            return (Dictionary<string, object?>)ConvertValue(document.RootElement)!;
        }
    }

    /// <summary>序列化响应对象（Dictionary/List/标量/null）。</summary>
    public static string Stringify(object? value) =>
        JsonSerializer.Serialize(value, SerializerOptions);

    private static object? ConvertValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject()
            .ToDictionary(p => p.Name, p => ConvertValue(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Select(ConvertValue).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var longValue)
            ? longValue
            : element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    /// <summary>取字符串字段：字符串原样、其他标量转文本、缺失/null 用默认值（与原版一致）。</summary>
    public static string Str(IReadOnlyDictionary<string, object?> body, string key, string def = "")
    {
        if (!body.TryGetValue(key, out var value) || value is null)
        {
            return def;
        }

        return value switch
        {
            string s => s,
            // C# bool.ToString() 是 "True"/"False"，与原版 Kotlin 的 "true"/"false" 对齐。
            bool b => b ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? def,
        };
    }

    /// <summary>取整数字段：数字截断取整、字符串尝试解析、其余用默认值（与原版一致）。</summary>
    public static int IntVal(IReadOnlyDictionary<string, object?> body, string key, int def = 0)
    {
        if (!body.TryGetValue(key, out var value))
        {
            return def;
        }

        return value switch
        {
            long l => (int)l,
            double d => (int)d,
            int i => i,
            string s => int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : def,
            _ => def,
        };
    }

    /// <summary>取布尔字段：布尔原样、字符串 "true"（不区分大小写）为真、其余用默认值（与原版一致）。</summary>
    public static bool BoolVal(IReadOnlyDictionary<string, object?> body, string key, bool def = false)
    {
        if (!body.TryGetValue(key, out var value))
        {
            return def;
        }

        return value switch
        {
            bool b => b,
            string s => string.Equals(s, "true", StringComparison.OrdinalIgnoreCase),
            _ => def,
        };
    }
}
