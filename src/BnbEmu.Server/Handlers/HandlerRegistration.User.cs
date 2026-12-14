using BnbEmu.Server.Handlers.User;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// 用户 handler 注册（User/），与 opcode_recv.yaml 逐项对应：
// op 65 MyInfoReq、66 UserRestrictReq、68 UserInfoDetailReq、70 GuildInfoReq、
// 73 UserInfoReq、74 WatchUserInfoReq、273 ChangeEquipReq、288 SweetieInfoReq、
// 301 MyPageReq，共 9 个。
public static partial class HandlerRegistration
{
    public static void RegisterUserHandlers(PacketRegistry registry, GameContext game)
    {
        registry.RegisterHandler(new MyInfoHandler(game));
        registry.RegisterHandler(new UserRestrictHandler(game));
        registry.RegisterHandler(new UserInfoDetailHandler(game));
        registry.RegisterHandler(new GuildInfoHandler(game));
        registry.RegisterHandler(new UserInfoHandler(game));
        registry.RegisterHandler(new WatchUserInfoHandler(game));
        registry.RegisterHandler(new ChangeEquipHandler(game));
        registry.RegisterHandler(new SweetieInfoHandler(game));
        registry.RegisterHandler(new MyPageHandler(game));
    }
}
