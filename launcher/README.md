# BnbEmu Launcher（.NET 版）

⚠ 纯 Vibe Coding 开发，代码未经人工审查。
⚠ 本版（2.0.0）是服务端从 Kotlin 移植到 .NET 10 后的适配版，**尚未在 Windows 实机验证**：
已验证的只有 Linux 上 `dotnet build -p:EnableWindowsTargeting=true` 编译通过（0 警告 0 错误）。
SDK 自动下载、publish、服务启动、客户端准备、自更新都需要在 Windows 上实测一遍再发布。

Windows 桌面启动器（WPF / .NET 10 / C#）：用 git 拉取 BnbEmu（.NET 版）最新源码、
准备 .NET 10 SDK，一键编译并运行后台服务；同时能把 `resource` 里的客户端资源
拼成一个可运行的客户端目录并直接启动游戏。
所有文件都放在启动器所在目录，不写注册表、不改系统环境变量
（唯一例外：NuGet 包缓存走系统默认位置，见下文）。

默认源码仓库是 `linv2/PopTag.NetCore@main`。旧版启动器的配置若还指向
Kotlin 版仓库 `krrr/BnbEmu`，启动时会自动迁移到新仓库并在日志里说明；
自己改过仓库的配置不会被动。

## 功能

- **源码走 git，不是 zip 下载**：内置 libgit2（LibGit2Sharp），目标机器**不需要装 git**。
  首次运行 `git clone` 当前分支到 `runtime/source`；之后启动只 `git fetch` 比对，
  显示「有 N 个新提交」，由用户点「拉取更新」执行快进对齐，不会擅自覆盖。
  克隆完整性以 `src/BnbEmu.Server/BnbEmu.Server.csproj` 是否存在为准
- **GitHub 访问通道可切换**：设置里可选 `Direct`（默认，直连 github.com）或 `gh-proxy mirror`。
  选镜像后源码 clone/更新、`resource` 子模块、更新清单和启动器 exe 全部走
  `https://gh-proxy.org/https://github.com/...`，github.com 拉不动时也能装起来；
  镜像只换「从哪取字节」，启动器 exe 仍要过 SHA-256、源码仍是 git 对象，篡改会被拒
- **中文用户提示**：系统显示语言是简体中文、且一条代理都没有（设置 / 环境变量 / 系统代理 /
  git 全局 `http.proxy` 全空）时，启动日志里会多一行中文提示「GitHub 慢可以切镜像站」；
  已经选了镜像或本来就有代理的用户不会看到这条（见 `Services/SystemLocale.cs`）
- **.NET 10 SDK 自动准备**（替代原版的 JDK + Maven 两套）：
  探测顺序是内置 `runtime/dotnet` → 系统已有的 SDK（`DOTNET_ROOT` → `PATH` →
  `%ProgramFiles%\dotnet`，每个候选都实跑 `dotnet --list-sdks` 验证，要求主版本 ≥ 10，
  多个可用时优先带 10.x 的）→ 都没有才从微软官方下载。
  下载走官方发布元数据
  `https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json`：
  取最新 10.x SDK 的 win-x64 zip 地址与 SHA-512，只认
  `builds.dotnet.microsoft.com` 这一个主机，下载后先验 SHA-512 再解压到
  `runtime/dotnet`，校验不过的包直接丢弃。界面上点 SDK 行的「Reinstall」
  会跳过探测、强制重下内置 SDK（系统 SDK 出问题时也能靠它自救）。
  注意：源码根的 `global.json` 把 SDK 钉在 10.0.x，只有 11+ SDK 的机器
  在源码目录里选不到 SDK，这种情况请点 Reinstall 装一份内置 10.x
- **后台服务**：编译与运行分离。只有源码提交 / 项目文件（csproj、
  `Directory.Build.props`、`global.json` 等）/ SDK 版本变化（或在源码里手改过）时，
  才在源码根执行一次
  `dotnet publish src/BnbEmu.Server/BnbEmu.Server.csproj -c Release -r win-x64 --self-contained false`
  输出到 `runtime/build/server`，并把凭证记进 `runtime/build/build-stamp.json`；
  平时启动直接运行 `runtime/build/server/BnbEmu.Server.exe`，工作目录是源码根
  （服务端按相对路径读 `Config.yaml`、`data/`、`resource/`，存档 `bnb.db` 也落在源码根）。
  发布是框架依赖的：运行时不在产物目录里，靠 `DOTNET_ROOT` 指向所用 SDK 自带的
  .NET 运行时，目标机器不需要另外装运行时。重编前会整个清空发布目录，
  避免源文件删除后残留旧 dll。服务进程用 Job Object 托管，
  启动器退出时不会留下孤儿进程。
  NuGet 还原会透传启动器解析出的代理（设置 → 环境变量 → 系统代理 → git 配置），
  避免「git 能拉源码、restore 却超时」；NuGet 包缓存用系统默认位置
  `%USERPROFILE%\.nuget\packages`，与用户自己跑 dotnet 时一致、可复用已有缓存
- **客户端资源按需准备**：`resource` 若是 git 子模块（`.gitmodules`），不跟源码一起下，
  点「启动客户端」时才初始化/更新；若仓库把 `resource` 直接随源码提交，
  启动器确认目录有内容后直接使用，不再要求子模块
- **一键启动客户端**：把 `resource/other` 里的 exe/dll/字体复制到 `runtime/client`，
  再把 `resource/{fx,CharTE,EmoTE}` 三个解包目录重新打包成 `fx.idd/idx` 等（C# 实现，
  不依赖 python，见下文），最后用该目录作为工作目录启动 `CA.exe`
- **提交详情**：列出本地版本到远端之间的所有提交（sha / 说明 / 作者 / 时间），可复制，
  也可切换到某个历史提交（回退态下次启动会从该提交重新编译）
- **启动器自己会更新**：从 GitHub Release 读 `latest.json`，发现新版本在顶部提示；
  下载后校验 SHA-256，退出后由脚本把 exe 换掉（旧版本留作 `.prev` 可回退），
  `runtime` 目录完全不动
- **不污染系统**：SDK / 源码 / 客户端 / 日志全部在启动器目录内；
  只有 NuGet 包缓存走用户目录默认位置（见上）

## 目录结构

```
<启动器目录>\
  BnbLauncher.exe
  BnbLauncher.exe.prev      # 上一版本，替换时留下；新版成功启动两次后自动清理
  update-apply.cmd          # 替换脚本（纯 ASCII + 相对路径，换完 exe 自己留着）
  launcher.config.json      # 设置（仓库、分支、代理、更新源…）
  runtime\
    state.json              # 已安装的提交与组件版本
    update\                 # 自更新暂存区：new.exe（下好的新版）、pending.json
    dotnet\                 # .NET 10 SDK（系统没有可用 SDK 时才下载到这里）
    build\                  # 服务端发布产物与编译凭证
      server\               #   dotnet publish 输出（BnbEmu.Server.exe + 依赖 dll）
      build-stamp.json      #   编译凭证（提交 / 项目文件哈希 / SDK 版本 / 产物文件数）
    source\                 # BnbEmu（.NET 版）源码（标准 git 仓库，含 .git）
      Config.yaml           #   服务端配置，工作目录即源码根
      bnb.db                #   服务端存档（SQLite，旧档表结构兼容）
      data\                 #   opcode 表等运行时数据
      resource\             #   客户端资源（子模块按需初始化，或随仓库提交）
    client\                 # 客户端运行目录（启动器拼出来的）
      CA.exe + *.dll + *.fft + nm.bik
      fx.idd / fx.idx / CharTE.* / EmoTE.*
      idd-stamps.json       # 各资源目录的打包指纹
    cache\                  # 下载缓存（装成功后安装包即删，只在失败重试时留着）
  logs\
    launcher-YYYYMMDD.log
```

启动器只认自己目录下的 `runtime`，删掉整个 `runtime` 就回到全新状态；
只想重打资源包的话，删掉 `runtime\client` 即可。旧版留下的
`runtime\jdk`、`runtime\maven`、`runtime\m2repo` 本版不再使用，可手动删除。

## 客户端资源打包

`runtime\client` 里的三个 `*.idd` / `*.idx` 是启动器**现打**的：算法照搬
`tools/data/idd_extract.py` + `idd_build.py`（依据 `reference/CA.exe.c` 反编译），
用 C# 重写在 `Services/IddCodec.cs` / `Services/IddArchiveBuilder.cs` 里。

- 输入是 `resource` 里 `fx`、`CharTE`、`EmoTE` 三个解包目录及其 `_idd_manifest.json`
- 条目按大小写不敏感的字典序重排（客户端 `sub_767490` 用 `_mbsicmp` 二分查找，顺序错就查不到资源）
- `seeded` 块重新加密并重算 `auxiliary = CRC32(seed, 明文)`，`_mm` 块重新压成 zlib 容器
- 没改过的条目直接复用上一次产物（或 manifest 里记录的原始 `.idd`）里的块字节，
  所以「原样解包 → 原样打包」逐字节一致，改一个文件也只重编那一块
- 打完会回读校验：idx 头/顺序/条目参数逐条比对，seeded 重算 CRC、`_mm` 解压比长度
- 资源目录用「相对路径 + 大小 + 修改时间」的滚动哈希当指纹，存在 `client\idd-stamps.json`；
  指纹没变就跳过整个打包（点一次启动约 1 秒），想完整重建客户端点「Reinstall」

## 启动器自更新

只换 `BnbLauncher.exe` 一个文件：`runtime\`（SDK、源码、客户端资源）完全不动，
所以一次更新就是下载一个 exe，不用重装、也不用重下几百 MB 的资源。

没用 Velopack / Squirrel 这类框架：它们的模型是「整个安装目录归框架管、每次更新重建
`current\`」，会逼着把 `runtime` 搬出去、老用户重下。这里只需要「换一个文件」这一件事。

### 流程

1. 启动时 `GET` 清单（依次尝试 `releases/download/launcher-latest/latest.json`
   和 `raw.../launcher/latest.json`），比版本号；有新版就在窗口顶部出横幅
2. 点「下载更新」→ 下到 `runtime\update\new-<版本>.exe.part`（支持断点续传）→ 校验长度与 SHA-256
3. 点「立即重启并更新」，或直接关掉启动器 → 写 `runtime\update\pending.json`、
   起一个脱离父进程的 `update-apply.cmd`，然后启动器退出
4. 脚本等启动器 PID **彻底退出**后：`BnbLauncher.exe` → `.prev`，`new.exe` → `BnbLauncher.exe`，
   再把启动器拉起来。任一步失败都会把 `.prev` 改回去，不会留下「目录里没有 exe」的状态
5. 下次启动对账：版本已经是目标版本就记一次成功，**连续成功两次**才删 `.prev`

选了镜像（设置 → GitHub access）时清单和 exe 都从镜像取：`latest.json` 里的 `exe.url` 写的是
github.com 的 release 资产地址，启动器读清单时就地换成镜像地址再下；长度与 SHA-256 校验仍在本地，
镜像换了字节会被直接丢弃。

几个实现细节值得记一笔：

- 运行中的 exe 不能删、不能覆盖，但**可以在同卷内改名** —— 整个替换流程就建立在这条上
- 替换脚本里没有任何路径字面量（全靠 `%~dp0` 和相对名），所以安装目录带中文也不会乱码；
  外部命令全部写成 `%SystemRoot%\System32\xxx.exe`，否则装了 Git for Windows 的机器上
  GNU `find` 会抢跑，等待循环直接失效、在 exe 还被占用时就去 move
- 替换脚本必须等进程退干净：启动器用 Job Object 托管服务，自己退出会带走服务，
  所以默认策略是「下好、下次启动生效」，点「立即重启并更新」会先把服务停掉

### 强制更新

清单里的 `minVersion` 高于当前版本时，启动服务 / 启动客户端会一起禁用，横幅上的按钮也只剩更新可用。
平时是 `0.0.0`（不强制）。

### 发布

⚠ .NET 版仓库目前**没有**原版那套 `.github/workflows/launcher-release.yml`，
仓库里的 `launcher/latest.json` 是占位清单（`version: 0.0.0`，不会被当作可用更新）。
正式发布前需要二选一：

- 把发布 workflow 移植过来（publish → 算 SHA-256 → 生成 `latest.json` →
  建版本 release（资产 `BnbLauncher.exe` + `latest.json`）→ 再把 `latest.json`
  覆盖上传到滚动 release `launcher-latest`），或
- 手工做同样的事：publish 出 exe、算好 `size` 与 `sha256`、填进 `latest.json`
  （`version` 与 csproj 的 `Version` 一致），建版本 release 并同步一份到
  滚动 tag `launcher-latest`，同时把仓库里的 `launcher/latest.json` 兜底副本更新成同一份。

两个约定：

- **不要**用 `/releases/latest/download/latest.json` 当清单地址：本仓库还有客户端资源的
  release，那个「latest」随时会被客户端那条抢走
- 版本号只有一个来源就是 `BnbLauncher.csproj` 的 `Version`（界面显示的就是它），
  发版时先改它，再生成清单

发完版可以用命令行验一遍清单和资产是否配套：

```powershell
.\BnbLauncher.exe --check-update --download
```

### 回退

新版起不来时，把 `BnbLauncher.exe.prev` 改名回 `BnbLauncher.exe` 即可；
或者删掉 `runtime\update\pending.json`，让启动器重新检查一遍。

### 已知限制

- 只有文件名是 `BnbLauncher.exe` 时才会自更新（脚本按固定文件名操作），改名的副本会禁用更新
- 没有代码签名：SmartScreen 仍会提示「未知发布者」；SHA-256 只能防下载损坏和镜像篡改，
  防不了 release 本身被换

## 构建

需要 .NET 10 SDK（仓库根 `global.json` 把 SDK 钉在 10.0.x）：

```powershell
# 调试运行
dotnet run --project BnbLauncher

# 发布单文件（自包含，目标机器不需要装 .NET 运行时即可跑启动器本身；
# 服务端编译仍需要 SDK，启动器会按上文自动准备）
dotnet publish BnbLauncher -c Release -o dist
```

或直接双击 `build.cmd`，产物在 `dist\BnbLauncher.exe`（单文件，约 60 MB）。

`launcher/Directory.Build.props` 是隔离文件：MSBuild 只导入离项目最近的一份，
有了它，仓库根那份给服务端用的 `Directory.Build.props`（net10.0 等）就不会
干扰启动器的 net10.0-windows 构建；它只保留 `BNB_BUILD_ROOT` 产物重定向。

### 关于 AOT

`.NET 10` 的 WPF **不支持** NativeAOT / 裁剪，开 `PublishAot=true` 会直接报
`error NETSDK1168: 启用剪裁时，不支持或不推荐使用 WPF`（WPF、WinForms 两个桌面栈都不支持）。
因此这里用「自包含 + 单文件 + 压缩」发布，效果上仍是「一个 exe，拷走即用」。
`BnbLauncher.csproj` 里保留了 `PublishAot` 开关与注释，将来 WPF 支持 AOT 时改一行即可。

## 命令行（无界面）

```powershell
.\BnbLauncher.exe --selftest            # 准备 .NET SDK + 检查远端分支 + clone（本地无仓库时）
.\BnbLauncher.exe --selftest --build    # 再按需编译一次服务端（不启动服务，端口被占时也能验编译）
.\BnbLauncher.exe --selftest --server   # 再把服务真正跑一遍后停止

.\BnbLauncher.exe --check-update        # 只查启动器自身有没有新版本（不发版也能验清单）
.\BnbLauncher.exe --check-update --download   # 顺便下载并校验 SHA-256，验证资产与清单配套

.\BnbLauncher.exe --prepare-client      # 只准备客户端目录（准备 resource/复制/打包），不启动游戏
.\BnbLauncher.exe --prepare-client --force   # 清空 runtime\client 并从头重建（重拷 other + 重打资源包）

.\BnbLauncher.exe --pack-idd <解包目录> <输出基名> [--force]
                                        # 单独把某个解包目录打成 idd/idx，等价于 idd_build.py
```

`--selftest` 的结果输出到控制台，同时写入 `logs\selftest-*.log`。
`--check-update` 的退出码：0 = 检查跑通（不管有没有新版本），1 = 失败。

## 配置项

| 字段 | 说明 |
| --- | --- |
| `owner` / `repo` / `branch` | 源码仓库与分支，默认 `linv2/PopTag.NetCore@main`；旧默认 `krrr/BnbEmu` 会自动迁移 |
| `autoStartServer` | 环境就绪后自动运行服务，默认 `true` |
| `autoCheckUpdates` | 启动时检测远端更新（只提示），默认 `true` |
| `autoCheckLauncher` | 启动时检查启动器自身更新，默认 `true` |
| `proxy` | 可选。HTTPS 代理，如 `http://127.0.0.1:7890`；留空自动检测环境变量 / 系统代理 / git 全局 `http.proxy`。libgit2 只支持 http/https 代理，SOCKS 会被忽略并退化为直连。解析出的代理同时透传给 NuGet 还原 |
| `mirror` | GitHub 访问通道：`direct`（默认，直连 github.com）或 `ghproxy`（经 `gh-proxy.org` 反代）。同时作用于源码 clone/更新、`resource` 子模块、更新清单与启动器 exe 下载；和 `proxy` 可叠加（先换成镜像地址，再按代理规则出网）。微软官方 SDK 下载不走镜像，但走代理 |

旧版配置里的 `jdkVendor` 等字段会被忽略，不需要手工清理。

## 说明

- 只支持 Windows 10 及以上（x64）。
- `runtime/source` 是标准 git 仓库，可直接进去 `git log` / `git diff` 排查；
  启动器只做 clone / fetch / pull，`state.json` 里的版本始终以仓库 HEAD 为准。
- 更新是对齐远端 tip（等价 `git pull --ff-only`，分叉时强制 `reset --hard`）。
  本地手改过源码时界面会先弹确认，避免误删。
- 若服务正在运行，源码与发布目录会被占用，同步/重编前请先停止服务（界面会禁用按钮）。
- 早期版本用 zip 落地的 `runtime/source` 没有 `.git`：启动时旧目录先挪到 `source.old-xxxxxx`，
  重新 clone 成功后删除，失败会自动还原。
- 客户端进程是**独立**进程：启动器退出不会带走它（服务则会被带走）。
  客户端连的是 `127.0.0.1`——`resource/other` 里的 exe/dll 是已经打过地址补丁的版本，
  想改成别的地址用 `tools/patch_ip.py` 重打后重新「准备客户端」。
- 端口：游戏 3838，Nexon passport 47611。
