using System.Text.Json.Serialization;

namespace BnbLauncher.Models;

/// <summary>
/// 「服务端发布产物可用」的凭证，只有 dotnet publish 成功后才会写出。
///
/// 不能靠比较源码和 dll 的修改时间来判断是否要重编：源码目录由 git 更新，
/// 被删除的文件不会留下任何「更新」痕迹，旧 dll 却还留在发布目录里；
/// 项目文件、Directory.Build.props、global.json、SDK 版本变化同样不会让
/// 源文件的时间戳变化。所以这里把「编译输入」的指纹和「编译输出」的规模
/// 一起记下来，判定时逐项比对，任何一项对不上或文件缺失都退回重新编译
/// （宁可多编，绝不跑旧代码）。
/// </summary>
public sealed class BuildStamp
{
    /// <summary>编译时的源码 HEAD commit。工作区脏时连同 Dirty 一起记，避免掩盖手改。</summary>
    [JsonPropertyName("sha")] public string? Sha { get; set; }

    [JsonPropertyName("dirty")] public bool Dirty { get; set; }

    /// <summary>
    /// 编译时工作区里「与编译相关」的改动指纹（见 GitSource.ReadWorkTree）。
    /// 干净工作区是 "clean"；用户在 runtime\source 里手改源码后也能正确识别
    /// 「改过了没重编」和「这批改动已经编译过」。
    /// </summary>
    [JsonPropertyName("workTreeHash")] public string? WorkTreeHash { get; set; }

    /// <summary>
    /// 项目文件的合并哈希（BnbEmu.Server.csproj + 仓库根的 Directory.Build.props /
    /// global.json 等，见 ServerBuild）：依赖版本、目标框架、SDK 钉版变化都要触发重编。
    /// </summary>
    [JsonPropertyName("projectHash")] public string? ProjectHash { get; set; }

    /// <summary>编译所用 .NET SDK 版本，换 SDK 后产物（运行时版本、apphost）可能不同。</summary>
    [JsonPropertyName("dotNetVersion")] public string? DotNetVersion { get; set; }

    /// <summary>发布目录里的文件数量：产物被删/被截断时能立刻发现。</summary>
    [JsonPropertyName("outputFileCount")] public int OutputFileCount { get; set; }

    [JsonPropertyName("builtAt")] public string? BuiltAt { get; set; }
}

/// <summary>客户端打包对应的 resource 提交凭证，写在 runtime\client\client-stamp.json。</summary>
public sealed class ClientBuildStamp
{
    [JsonPropertyName("resourceSha")] public string? ResourceSha { get; set; }
}
