using BnbEmu.Server.Handlers.Shop;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// 商城 handler 注册（Shop/），与 opcode_recv.yaml 逐项对应：
// op 37 ShopUserSyncReq、258 ShopPackageMapReq、264 UserItemListReq、267 BuyItemReq、
// 276 ShopCatalogReq、277 ChargeNxReq、278 ShopStringTableReq、294 ShopInvenSyncReq、
// 315 EnterShopReq、316 ShopConnStateReq、317 ShopSyncReq，共 11 个。
public static partial class HandlerRegistration
{
    public static void RegisterShopHandlers(PacketRegistry registry, GameContext game)
    {
        registry.RegisterHandler(new ShopUserSyncHandler(game));
        registry.RegisterHandler(new ShopPackageMapHandler(game));
        registry.RegisterHandler(new UserItemListHandler(game));
        registry.RegisterHandler(new BuyItemHandler(game));
        registry.RegisterHandler(new ShopCatalogHandler(game));
        registry.RegisterHandler(new ChargeNxHandler(game));
        registry.RegisterHandler(new ShopStringTableHandler(game));
        registry.RegisterHandler(new ShopInvenSyncHandler(game));
        registry.RegisterHandler(new EnterShopHandler(game));
        registry.RegisterHandler(new ShopConnStateHandler(game));
        registry.RegisterHandler(new ShopSyncHandler(game));
    }
}
