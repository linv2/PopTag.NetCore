namespace BnbEmu.Server.Domain;

// 角色类型（bomber id）。早期角色是美服官方命名，由于关服早，后面的角色直接用韩服名。
// 数值即协议/资源表下标（0..31），禁止重排；声明顺序与原版 constants.kt 一致
//（含 SuperMoss=17 写在 Erini=16 之前这一历史顺序）。
public enum CharacterType
{
    // 皮蛋
    Dao = 0,
    // 黑妞
    Diz = 1,
    // 小强
    Moss = 2,
    // 葱头
    Melvin = 3,
    // 蓝蓝
    Marid = 4,
    // 宝宝
    Boz = 5,
    // 小乖
    Ike = 6,
    // 胖墩
    Plunk = 7,
    // 月野兔
    Daltokki = 8,
    // 小忽
    Su = 9,
    // 蓝妹妹。又叫 Luxury Marid
    PoshEvie = 10,
    // 墩小爷
    LuxuryKephi = 11,
    // 超级小乖
    SuperUni = 12,
    SuperUni1 = 13,
    // 皮蛋超人
    SuperDao = 14,
    // 超级月野兔
    SuperDaltokki = 15,
    // 超级小强
    SuperMoss = 17,
    // 洋葱妹妹
    Erini = 16,
    // 超级黑妞
    SuperDiz = 18,
    // 雷
    Ray = 19,
    // AI 专用 NPC（N01..N05，玩家不可选，!char 可强制）
    GstaZombie = 20,
    Thrilla = 21,
    ZombieSue = 22,
    MrGhooost = 23,
    Npc05 = 24,
    // 超级小忽
    SuperSu = 25,
    // 露西
    Lucy = 26,
    // 超级雷
    SuperRay = 27,
    // 超级露西
    SuperLucy = 28,
    // 超级洋葱妹妹
    SuperErini = 29,
    // 隐藏角色：海盗船长 / 圣诞老人（30/31 顺序待真机看形象定）
    Lodumani = 30,
    Santa = 31,
}

// 领域层共用常量（原 constants.kt 顶层 const 的收口）。
public static class DomainConstants
{
    // 会话槽位上限 —— 真端 MAX_SESSION_SLOTS（reference/古早真端ts实现/src/FXGS/Defs.ts:109）。
    // 房间恒为 8 槽；地图的 maxPlayer 可以小于它（4 人图 / 1 人的广场图），
    // 超过它的地图人数一律按 8 截断（GameSession.ts:1384 LaunchGameStage）。
    public const int MaxSessionSlots = 8;

    // 角色 ID 上限。
    // 槽位元数据里只有 6 位（Slot.bomber = meta[1]，客户端按 & 0x3F 取），但客户端真正能用的
    // 只有 0..31：CBomberAttr 的表来自 Attr/BomberAttr.bin = 32 条记录，sub_6B426D(id)
    // 开头就是 if (a2 > 0x1F) return 0（见 docs/client/character-resource-mapping.md）。
    // 32..63 塞得进槽位却查不到资源，客户端会退化成默认形象 —— 与其让人以为命令生效了，不如直接拒收。
    public const int MaxBomberId = 31;
}

// op 60 ItemDef 的物品分类（客户端 ItemDef.category，u8）。
//
// 分类决定了三件事，所以各处不要写裸数字：
//  1. 装备大类（sub_67884E）→ 复合槽位 = 24 × 大类 + 子槽，见 InventoryRules.EquipGroupOfCategory；
//  2. op 100 SetPlayer 的三段装扮清单走哪一段，见 Packets.Room 的 SetPlayer；
//  3. 是否可以堆叠 / 是否是消耗品，见 InventoryRules.IsStackableCategory。
//
// 只列本模拟器实际用到、且已在基础表（data/item_def_base.bin）或客户端分支里验证过的分类；
// 其余（1/2/9/20/33/36/41/42）只在 InventoryRules.EquipGroupOfCategory 的映射表里出现。
public static class ItemCategory
{
    // 3 = 角色表情/动作模型表（Dao/Bazzi…，op 60 里按当前角色重写的那些条目）
    public const int CharacterModel = 3;

    // 4 = 胜利/庆祝动画（Item/Fanfare###）
    public const int Fanfare = 4;

    // 5 = 勋章效果/等级图标特效（MyPage 槽 MPDecoSlot06「勋章效果」；客户端
    // 0x00694982 按 item_id 查定义，skin→Level/Rotate%03d、param→Level/Twinkle%03d）
    public const int LevelIconEffect = 5;

    // 10 = 装扮背景 / 旗帜 / 边框（Item/ShopDeco，大类 9，槽位 216~239）
    public const int SlotDeco = 10;

    // 12 = 角色特效（Item/CharDeco，大类 10，走 op 100 的 count2）
    public const int CharDeco = 12;

    // 13 = 道具袋 / 背包等级卡（客户端不可穿戴：sub_67884E(13) == 0）
    public const int ItemBag = 13;

    // 14 = 水泡皮肤（Item/Bomb，大类 10，但 op 100 只认尾部 f32 = param）
    public const int Bomb = 14;

    // 15 = 喇叭等消耗品（Item/ItemSpeaker；基础角色卡 itemId=1 Dao 也落这类，不可穿戴。
    // megaphone 对话框按 (cat=15, param) 查定义取 name 作图标记录名，param 即喇叭变体键
    // 0..11；Dao 的 param 必须为 -1 避开变体键，否则先匹配到 Dao、图标名 "Dao" 无记录而空白）
    public const int Speaker = 15;

    // 16 = 进阶角色卡（如 2082 蓝妹妹，大类 6，槽位 144~167）
    public const int AdvanceCard = 16;

    // 18 = 名牌背景 ID deco（Icon/ItemIDdeco_C###，大类 9；skinId 即 IDDeco/IDDeco_C%03d 序号）
    public const int IdDeco = 18;

    // 19 = 纸娃娃（CGOAvatar，大类 5，走 op 100 的 count3，要求 param > 0）
    public const int Avatar = 19;

    // 20 = 超级幻影
    public const int AdvanceBlur = 20;

    // 28 = 段位背景（GradeDeco/GradeDeco_S###，大类 9；target_char_id 即 S### 样式号）
    public const int GradeDeco = 28;

    // 29 = 天梯段位装饰（LadderDeco/LadderDeco_*，大类 9）
    public const int LadderDeco = 29;

    // 31 = 情侣戒指（Item/ItemCoupleRing##）
    public const int CoupleRing = 31;

    // 9 = 高级票（Item/PremiumTicketDay/Month）。客户端商城图标不走 op 60 定义表，
    // 直接拿目录 desc 当资源名（CA.exe 0x00661BE6：cat 9/17 与套装类走 desc 分支），
    // 下发目录时 desc 不得精简清空，否则图标回落 Icon/Set_defaulticon。
    public const int PremiumTicket = 9;

    // 21/22/23 = 商城套装（desc 恒为 Icon/Set_defaulticon，子商品经 op 66 展开）。
    // 与 cat 9 同理，客户端图标直接读目录 desc，下发时须保留。
    public const int ShopSet21 = 21;
    public const int ShopSet22 = 22;
    public const int ShopSet23 = 23;

    // 33 = 双倍经验/金币卡（Item/DoubleExp01 等）。op 60 定义图标构建对 cat 33
    // 返回空串（CA.exe 0x0067688A 跳转表 case 0），商城图标回落目录 desc，
    // 下发时 desc 不得精简清空。
    public const int DoubleCard = 33;
}
