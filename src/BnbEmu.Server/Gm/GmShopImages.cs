using System.Globalization;
using System.Security;
using BnbEmu.Server.Data;

namespace BnbEmu.Server.Gm;

/// <summary>
/// GM 商城物品图片接入位。
/// 约定目录 data/gm/images/：优先 {item_id}.png，回退 {orig_prod_id}.png。
/// 客户端资源提取的真实图标放这里即可被 GM 页面引用（提取脚本预留
/// tools/extract_shop_icons.py，见 docs/gm-shop.md）；提取图标默认不进公开仓库
/// （.gitignore 排除实际图片，只保留说明文件）。
/// 无真实图标时返回按分类配色的占位 SVG（明确标注「占位」），不冒充真实图标。
/// 文件名只由整数 id 拼装，天然防目录穿越；不接受任意路径参数。
/// </summary>
public sealed class GmShopImages
{
    private readonly Func<string?> _imageDirectoryResolver;

    /// <param name="imageDirectory">图片目录（缺省按 data/gm/images 定位；测试可注入临时目录）。</param>
    public GmShopImages(string? imageDirectory = null)
    {
        _imageDirectoryResolver = imageDirectory is not null
            ? () => imageDirectory
            : ResolveDefaultDirectory;
    }

    /// <summary>图片响应：内容字节 + Content-Type + 是否为真实图标（false=占位图）。</summary>
    public sealed record ImageResult(byte[] Bytes, string ContentType, bool IsRealIcon);

    /// <summary>按 itemId → origProdId 顺序找真实图标，找不到返回分类占位 SVG。</summary>
    public ImageResult GetImage(int itemId, int origProdId, int category, string? name = null)
    {
        var directory = _imageDirectoryResolver();
        if (directory is not null)
        {
            foreach (var id in new[] { itemId, origProdId })
            {
                if (id <= 0)
                {
                    continue;
                }

                // 文件名仅整数 + 固定扩展名，无路径分隔符可注入。
                var path = Path.Combine(
                    directory, id.ToString(CultureInfo.InvariantCulture) + ".png");
                if (File.Exists(path))
                {
                    return new ImageResult(File.ReadAllBytes(path), "image/png", true);
                }
            }
        }

        return new ImageResult(
            System.Text.Encoding.UTF8.GetBytes(PlaceholderSvg(category, name)),
            "image/svg+xml; charset=utf-8",
            false);
    }

    /// <summary>分类占位 SVG：分类配色 + 分类名首字 + 「占位」标注，名称经 XML 转义防注入。</summary>
    public static string PlaceholderSvg(int category, string? name = null)
    {
        var (background, foreground) = CategoryColors(category);
        var label = GmShopService.CategoryName(category);
        var initial = label.Length > 0 ? label[..1] : "?";
        var title = SecurityElement.Escape(
            string.IsNullOrWhiteSpace(name) ? label : name) ?? label;
        return $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="96" height="96" viewBox="0 0 96 96">
              <rect width="96" height="96" rx="12" fill="{background}"/>
              <text x="48" y="46" font-size="34" font-family="sans-serif" font-weight="bold"
                    fill="{foreground}" text-anchor="middle">{SecurityElement.Escape(initial)}</text>
              <text x="48" y="68" font-size="13" font-family="sans-serif"
                    fill="{foreground}" text-anchor="middle">{SecurityElement.Escape(label)}</text>
              <text x="48" y="86" font-size="11" font-family="sans-serif"
                    fill="{foreground}" text-anchor="middle" opacity="0.75">占位图</text>
              <title>{title}</title>
            </svg>
            """;
    }

    // 分类配色仅为占位区分度，与客户端素材无关。
    private static (string Background, string Foreground) CategoryColors(int category) =>
        category switch
        {
            19 => ("#f7c8d8", "#7a2440"),
            18 => ("#c8dcf7", "#244a7a"),
            14 => ("#c8f7e3", "#1c5c40"),
            12 => ("#e3c8f7", "#4a247a"),
            10 => ("#f7e8c8", "#7a5a24"),
            3 => ("#f7d8c8", "#7a4024"),
            21 or 22 or 23 => ("#fff0b3", "#7a6210"),
            _ => ("#dde3ea", "#3c4a5a"),
        };

    private static string? ResolveDefaultDirectory()
    {
        try
        {
            return Path.Combine(DataResource.ResolveDirectoryPath("data/gm"), "images");
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
