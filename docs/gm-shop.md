# GM 商城维护与人物管理设计

本文说明 GM 控制台「商城维护」区块的设计、后端 API 契约、覆盖层存储与图片接入方式，并记录二期人物管理/装备插槽/背包与商城的联动。面向维护者与后续开发；使用入口与概要见 [README 的 GM 商城维护章节](../README.md)，放图规则的简版见 [data/gm/images/README.md](../data/gm/images/README.md)。

## 目标与非目标

目标：

- 在不改基础商城数据、不重启服务端的前提下，调整商城物品的价格（`price1` 常规价 / `price2` 折扣价）与上下架状态。
- 浏览体验仿客户端商城/背包的明快游戏风：天空蓝 + 奶油色基调、圆角卡片与柔和阴影、客户端式分类标签、物品卡片（图片区 + 金色价格牌 + 上下架徽标/滑动开关），方便按分类找货、批量维护。GM 控制台整体同风格；二期人物面板、装备插槽、背包网格沿用同一套样式变量（天空蓝/奶油色、圆角卡片、柔和阴影、克制动效、响应式、单文件无 CDN）。
- 改动可一键恢复默认，且随 `bnb.db` 备份一起保存。

非目标：

- 不新增/删除商城物品，不改物品的分类、数量、币种（`payType`）、`periodType` 等基础属性；这些仍由基础商城数据决定。
- 不向已在商城内的玩家推送目录刷新（见「热更新行为」）。
- 不随仓库分发从客户端提取的真实图标（见「图片接入」）。

## 数据模型：覆盖层表 shop_item_overrides

基础目录是只读的既有商城数据；GM 的改动写入 `bnb.db` 的覆盖层表 `shop_item_overrides`，下发目录时把覆盖叠加到基础条目上：

- 以 `origProdId`（数据源原始商品号）为逻辑键，一件物品至多一条覆盖记录。注意下发给客户端的 `prodId` 是重编号后的顺序号，不作键使用，避免目录增删后键漂移。
- 覆盖内容只有三项：`price1`、`price2`、`listed`（是否上架）。无覆盖记录 = 默认价格、默认上架；「恢复默认」即删除对应覆盖记录，而不是把默认值再写一遍。
- 列表中的 `modified` 表示该物品存在覆盖；`basePrice1`/`basePrice2` 是基础目录的原始价格，供页面对照显示。
- `catalogHash` 是当前生效目录（基础目录 + 覆盖叠加后）的指纹，任何改价/上下架/恢复默认后都会变化，页面顶部展示其前段、悬停可见完整值，用于确认「目录确实变了」。
- 覆盖随 `bnb.db` 一起备份/恢复；旧版 `bnb.db` 没有这张表时由服务端建表补齐，不影响既有存档表。

## 热更新行为

- 保存（单件/批量/恢复默认）成功后，服务端内存中的生效目录立即更新，后续进入商城的玩家拿到新目录，**无需重启服务端**。
- **已在商城内的玩家不会被主动刷新，需退出重进商城才看到新目录**；GM 页面每次操作成功后都会明确提示这一点。给玩家调价/下架前请先知会，或选在无人逛商城时操作。
- 下架的物品不再出现在新下发的目录中；已购买到背包的物品不受上下架影响。
- 批量操作以服务端响应为准：响应含 `updated`（实际更新件数）与最新 `listedItems`/`modifiedCount`/`catalogHash`，页面据此刷新分类计数与列表。

## API 契约

全部接口走 GM 鉴权：请求头 `X-GM-Token`（与既有 GM API 一致）。成功响应含 `ok: true`；失败为 `ok: false` 加 `error` 文案，页面直接展示。

| 方法与路径 | 请求 | 响应要点 |
|---|---|---|
| `GET /api/shop/categories` | — | `catalogHash`、`totalItems`、`listedItems`、`modifiedCount`、`categories[]`（每项 `category`/`name`/`count`/`listedCount`/`modifiedCount`） |
| `GET /api/shop/items` | 查询参数 `cat`（分类号，`-1`=全部）、`q`（名称或 ID 搜索）、`listed`（`all`/`listed`/`unlisted`）、`modifiedOnly`（`true`/`false`）、`page`、`size` | `total`、`page`、`size`、`catalogHash`、`items[]`（每项含 `origProdId`/`prodId`/`itemId`/`name`/`category`/`categoryName`/`periodType`/`count`/`payType`/`currency`/`price1`/`price2`/`basePrice1`/`basePrice2`/`listed`/`modified`/`imageUrl`） |
| `POST /api/shop/item` | JSON `{origProdId, price1, price2, listed}` | `message`、`catalogHash`、`listedItems`、`modifiedCount`、`item`（更新后的条目） |
| `POST /api/shop/item/reset` | JSON `{origProdId}` | 同上 |
| `POST /api/shop/batch` | JSON `{origProdIds: [...], listed?, price1?, price2?}`，可选字段未传表示不改该项 | `message`、`catalogHash`、`listedItems`、`modifiedCount`、`updated` |
| `POST /api/shop/reset` | JSON `{origProdIds: [...]}`，**空数组表示全部恢复默认** | 同批量 |
| `GET /api/shop/image` | 查询参数 `itemId`、`origProdId`、`cat`（即列表条目的 `imageUrl`） | 真实图标 PNG，或无真实图标时的分类占位 SVG |
| `GET /api/shop/by-item` | 查询参数 `itemId` | `itemId`、`items[]`（同列表条目形状；背包/插槽「查看商城条目」用，展示价格/上下架后可定位到商城搜索） |

币种说明：`payType` 取值 `0`=NX Cash（点券）、`1`=Lucci（金币）、`2`=GCoupon；`currency` 为后端给出的币种文案，页面优先展示它、缺失时按 `payType` 映射。`periodType` 语义未完全逆向，页面只原样展示数值、不臆测为天数等含义。

图片接口的鉴权例外：浏览器 `<img>` 带不了 `X-GM-Token` 请求头，前端在已填写 token 时把 `&token=...` 追加到 `imageUrl` 后再作 `img src`。带 token 的图片链接不要外传（可能留在浏览器历史/日志里）；GM 控制台本身应只绑本机或走 SSH 隧道，见 README 配置章节。

## 前端说明

页面为单文件 `data/gm/index.html`，无外部 CDN/字体/脚本依赖；商城区块与既有账号/房间/物品搜索并存、互不影响，商城加载失败只在商城消息区报错。

- 分类页签横排可滚动，含「全部」；页签上显示 `已上架/总数`，有覆盖的分类另标「已修改 N」。
- 工具栏：搜索框（输入防抖 + 回车/按钮）、上下架筛选、只看已修改、每页条数（24/48/96，默认 48）；底部分页（上一页/下一页 + 第 X/Y 页、共 N 件），筛选或下架导致当前页越界时自动回退到最后一页。
- 卡片：图片、名称、分类与三类 ID、数量与 `periodType`、价格与币种、原价对照（已修改时）、已上架/已下架徽标、已修改标记；卡内可改价保存、上下架开关、恢复默认（未修改时禁用），以及「发给当前人物」（见下节）。
- 批量：卡片勾选（跨页保留）、全选本页（含半选态）、批量上架/下架、批量改价（价1/价2 留空表示该价不改，至少填一个）、勾选恢复默认、全部恢复默认（后两者有确认框）。
- 价格输入前端校验为非负整数；操作期间控件禁用防重复提交；成功后刷新分类计数与列表并显示结果消息与重进商城提示。
- 视觉与动效：单文件内嵌 CSS、系统字体栈、纯 CSS 泡泡/价格牌/开关装饰，无外部 CDN/字体/图片；悬停卡片轻微浮起、上下架开关圆钮滑动、保存成功底部气泡提示，`prefers-reduced-motion` 时关闭动效。桌面双栏 + 商城卡片网格，手机单栏、卡片网格自动收窄，分页渲染（默认 48 件/页）不卡。
- 安全：全页（含人物列表/房间/物品搜索）一律用 `createElement` + `textContent` 构建 DOM，人物名、物品名等后端数据不拼 HTML 字符串，避免 XSS；静态按钮的 `onclick` 只调用页面自身函数，不带后端数据。
- 占位图提示：区块说明与图片 `alt`/`title` 均注明「无真实图标时为分类占位图，并非真实图标」，不冒充真实图标。

## 二期：人物管理 / 装备插槽 / 背包联动

页面左侧人物列表展示在线状态、等级、Lucci、Cash 与当前角色（列表接口只给 `bomber` 编号时先显示编号，选中任意人物后由详情 `characters` 补全角色名缓存）；点选后右侧依次为人物管理、装备插槽、背包，操作成功后自动刷新列表与详情并弹成功气泡，商城目录不随人物操作重拉（避免打断商城浏览位置）。

- 人物管理：角色展示区（角色名首字泡泡头像占位、角色名/账号/userId/在线/胜平负/背包与已穿戴件数/座右铭爱好）+ 等级/经验/Lucci/Cash 统计格；编辑区含等级+经验（一起提交 `expRemainder`，不再清零经验）、Lucci、Cash、角色下拉（`characters[{value,name}]`）；保留按物品 ID 发物品（累加/设为）。
- 装备插槽：`inventory` 中 `equipped` 条目按 `equipGroup` 分组（组名 `equipGroupName`），格内展示图片、名称、复合槽位 `equipSlot` 与子槽 `subSlot`、过期时间；「卸下」走 `POST /api/account/unequip` 回背包，「查看商城」走 by-item 联动。
- 背包：未穿戴条目以客户端式背包格展示（图片、右下数量徽标、名称、ID/分类/大类、过期时间）。改数量走 `POST /api/account/item/count`（填 0 删条目，有确认）；删除同走 count=0 并二次确认，只删未穿戴条目、不影响已穿戴同 ID 装备（删物品接口 `/api/account/item/delete` 保留未用在此处）；清背包二次确认并保留装备与扩容。
- 穿戴：`equipGroup=0` 时穿戴按钮禁用并注明不可穿戴；可穿戴时槽位输入预填 `suggestedEquipSlot` 且可改，提交 `POST /api/account/equip {accountKey,itemId,equipSlot}`，槽位留空则不传 `equipSlot`、由后端用建议槽位；同槽位旧装备由后端自动退回背包。
- 过期时间：`expireAt` 单位原版未注明，页面仅当数值像秒/毫秒级时间戳时格式化为日期，其余原样展示并注明单位待校准，不臆测。
- 商城联动双向：背包/插槽「查看商城条目」调 `GET /api/shop/by-item?itemId=`，在背包下方列出条目价格/上下架/已修改，「定位到商城搜索」重置商城分类与筛选、按物品 ID 搜索并滚动到商城区；商城卡片「发给当前人物」调 `POST /api/account/item/give {accountKey,itemId,count:1,mode:'add'}`，未选人物时提示先选且不发请求，成功后刷新人物与背包。物品搜索结果也可「查看商城」。
- 人物二期 API：`GET /api/account?key=`（详情含 `cash`/`bomber`/`bomberName`/`characters[]`，`inventory[]` 每项含 `itemId`/`name`/`category`/`count`/`equipSlot`/`equipped`/`equipGroup`/`equipGroupName`/`subSlot`/`suggestedEquipSlot`/`expireAt`/`arg1`/`imageUrl`）、`POST /api/account/cash {accountKey,cash}`、`POST /api/account/character {accountKey,bomber}`、`POST /api/account/item/count {accountKey,itemId,count}`、`POST /api/account/equip {accountKey,itemId,equipSlot?}`、`POST /api/account/unequip {accountKey,itemId}`；既有改金币/等级/发物品/删物品/清背包/物品搜索不变。背包/插槽图片同样走 `imageUrl`，有 token 时追加编码后的 `&token=`。

## 图片接入

真实图标是可选增强：没有图标时商城维护功能完整可用，只是卡片显示分类占位 SVG。

目录与命名约定（详见 [data/gm/images/README.md](../data/gm/images/README.md)）：

1. 优先 `data/gm/images/{item_id}.png`（物品 ID）；
2. 回退 `data/gm/images/{orig_prod_id}.png`（原始商品号，适合一图对应单个商品条目的情况）；
3. 都没有时后端返回按分类区分的占位 SVG。

约定细节：

- 文件名用十进制 ID、不加前导零，扩展名小写 `.png`；建议正方形、透明底，边长 64 或 128 像素即可（页面显示 56×56，属建议而非硬性要求）。
- 同一 `item_id` 的多个商品条目共用一张 `{item_id}.png`；需要区分条目时用 `{orig_prod_id}.png`，但注意优先级是 `item_id` 图在前——两者同时存在时以 `item_id` 图为准。
- 放入图片后刷新 GM 页面验证是否生效；是否需要重启服务端取决于后端图片读取是否带缓存，当前未验证（见下）。

版权与仓库边界：从客户端资源提取的图标属于原厂商素材，**默认不进公开仓库**。`.gitignore` 已排除 `data/gm/images/` 下的实际图片、仅保留 `README.md`；本地放入的图标只随部署环境走，不要用 `git add -f` 强行提交。自行绘制/有授权的图标如需入库，先单独确认再调整忽略规则。

后续提取脚本预留位置：`tools/extract_shop_icons.py`。**该脚本当前不存在、尚未实现**，仅预留命名与职责约定：将来从本地客户端资源中提取图标、按上述 `{item_id}.png` 规则输出到 `data/gm/images/`（输出天然被 `.gitignore` 排除），并输出一份映射核对清单（item_id ↔ 来源资源名）供人工抽查。实现时需注意：只读本地客户端资源、不联网下载素材；提取结果不自动提交；映射拿不准的条目宁可跳过并报告、不要错配图标。

## 未验证清单

以下均未实机验证，不夸大：

- 真实客户端退出重进商城后看到新价格/上下架结果（热更新的端到端行为）。
- 已在商城内的玩家确实不刷新、重进后才更新这一边界行为。
- 放入真实图标后占位 SVG 与真实图标的实际切换，以及是否需重启服务端才生效（图片缓存行为）。
- `price2`（折扣价）在真实客户端商城中的展示与实际扣款取价。
- 大目录下分页/搜索/批量操作的性能与批量部分失败时的确切语义（以服务端响应 `updated` 与错误文案为准）。
- `tools/extract_shop_icons.py` 未实现，图标提取路径整体未验证。
- 二期人物操作在真实客户端中的外观/背包刷新：改角色、穿戴、卸下、改数量、清背包、商城发放后，在线同步包是否被玩家当前舞台（大厅/房间/商城）接受，还是需重登/回大厅才刷新，未实机验证（页面以服务端响应文案为准）。
- 穿戴子槽公式仅四类已查清并自动推导（水泡子槽 9、进阶卡子槽=targetCharId、装扮背景子槽=targetCharId+3、名牌子槽 0）；其余分类 `suggestedEquipSlot` 为空、须在页面显式填写复合槽位，后端不编公式。真实客户端各分类子槽与同槽冲突退回背包的表现未实机确认。
- `expireAt` 过期值单位未确认，页面日期格式化仅为疑似时间戳时的展示推测。
