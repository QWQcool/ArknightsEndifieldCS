using System.Net;
using Endfield.Server.Admin;
using Endfield.Server.Assets;
using Endfield.Server.ConfSv;
using Endfield.Server.Game;
using Endfield.Server.Game.Systems;
using Endfield.Server.Network;
using Endfield.Server.Options;
using Endfield.Server.Storage;
using Microsoft.AspNetCore.Connections;

namespace Endfield.Server;

public static class ServerHostFactory
{
    public static WebApplication CreateApp(ServerOptions options)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(c =>
        {
            c.SingleLine = true;
            c.TimestampFormat = "HH:mm:ss ";
        });
        builder.Logging.SetMinimumLevel(LogLevel.Information);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        var (confIp, confPort) = options.ParseConfEndpoint();
        var adminEnabled = options.EnableAdminConsole && !string.IsNullOrWhiteSpace(options.AdminAddr);
        var (adminIp, adminPort) = adminEnabled ? options.ParseAdminEndpoint() : (IPAddress.None, -1);
        var sharesAdminWithConf = adminEnabled &&
                                  AdminEndpointBinding.NormalizeIp(adminIp).Equals(AdminEndpointBinding.NormalizeIp(confIp)) &&
                                  adminPort == confPort &&
                                  adminPort > 0;
        var adminBinding = new AdminEndpointBinding(confIp, confPort, adminEnabled, adminIp, adminPort, sharesAdminWithConf);

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(confIp, confPort, listen =>
            {
                adminBinding.SetConfListenOptions(listen);
                if (sharesAdminWithConf)
                {
                    listen.Use(next => conn =>
                    {
                        conn.Features.Set<IAdminListenerFeature>(AdminListenerFeature.Instance);
                        return next(conn);
                    });
                }
            });

            if (adminEnabled && !sharesAdminWithConf)
            {
                kestrel.Listen(adminIp, adminPort, listen =>
                {
                    adminBinding.SetAdminListenOptions(listen);
                    listen.Use(next => conn =>
                    {
                        conn.Features.Set<IAdminListenerFeature>(AdminListenerFeature.Instance);
                        return next(conn);
                    });
                });
            }
        });

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(adminBinding);
        builder.Services.AddSingleton<AssetManager>();
        builder.Services.AddSingleton<IPlayerStore, JsonPlayerStore>();
        builder.Services.AddSingleton<SessionRegistry>();
        builder.Services.AddSingleton<TrainerStateStore>();
        builder.Services.AddSingleton<ActiveDungeonRegistry>();
        builder.Services.AddSingleton<InventoryService>();
        builder.Services.AddSingleton<SceneService>();
        builder.Services.AddSingleton<LoginSyncService>();
        builder.Services.AddSingleton<PlayerHandlers>();
        builder.Services.AddSingleton<CharBagHandlers>();
        builder.Services.AddSingleton<GachaHandlers>();
        builder.Services.AddSingleton<GrowthHandlers>();
        builder.Services.AddSingleton<ItemBagAndShopHandlers>();
        builder.Services.AddSingleton<GmCommandService>();
        builder.Services.AddSingleton<BoxImporterService>();
        builder.Services.AddSingleton<BattleAndDungeonHandlers>();
        builder.Services.AddSingleton<MissionAndDialogHandlers>();
        builder.Services.AddSingleton<FactoryHandlers>();
        builder.Services.AddSingleton<UnhandledPacketTracker>();
        builder.Services.AddSingleton<EquipAndGemHandlers>();
        builder.Services.AddSingleton<SpaceshipHandlers>();
        builder.Services.AddSingleton<WorldPoiAndExplorationHandlers>();
        builder.Services.AddSingleton<MailRedDotAndBpHandlers>();
        builder.Services.AddSingleton<FactoryAdvancedHandlers>();
        builder.Services.AddSingleton<WorldEnergySettlementAndProfileHandlers>();
        builder.Services.AddSingleton<CharShopAndBagExtrasHandlers>();
        builder.Services.AddSingleton<SceneScriptsAndDungeonExtrasHandlers>();
        builder.Services.AddSingleton<ProfileSnsWikiAndSystemHandlers>();
        builder.Services.AddSingleton<RanchRaidGamblingAndActivityHandlers>();
        builder.Services.AddSingleton<InnManagementHandlers>();
        builder.Services.AddSingleton<MultiplayerRoomHandlers>();
        builder.Services.AddSingleton<SocialAndFriendHandlers>();
        builder.Services.AddSingleton<PacketDispatcher>();
        builder.Services.AddSingleton<GameTcpServer>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<GameTcpServer>());
        builder.Services.AddHostedService<FactoryProductionTicker>();

        var app = builder.Build();
        var sessionRegistry = app.Services.GetRequiredService<SessionRegistry>();
        var multiplayerRoomHandlers = app.Services.GetRequiredService<MultiplayerRoomHandlers>();
        var activeDungeonRegistry = app.Services.GetRequiredService<ActiveDungeonRegistry>();
        sessionRegistry.RegisterDisconnectHook(multiplayerRoomHandlers.OnPlayerDisconnectedAsync);
        sessionRegistry.RegisterDisconnectHook(activeDungeonRegistry.OnPlayerDisconnectedAsync);
        app.MapConfEndpoints(options);
        app.MapAdminEndpoints(options);
        return app;
    }
}

public static class Program
{
    public static async Task Main(string[] args)
    {
        var options = ServerOptions.ParseArgs(args);

        Console.WriteLine("""
            ===================================================
             ArknightsEndifieldCS - Unified .NET 9 Game Server
            ===================================================
            """);

        await using var app = ServerHostFactory.CreateApp(options);
        Console.WriteLine($"  HTTP ConfSv : http://{options.ConfAddr}");
        Console.WriteLine($"  TCP  GameSv : tcp://{options.GameAddr}");
        if (options.EnableAdminConsole && !string.IsNullOrWhiteSpace(options.AdminAddr))
            Console.WriteLine($"  Web  Admin  : http://{options.AdminAddr}");
        Console.WriteLine($"  Assets Dir  : {options.ResolveAssetsDir()}");
        Console.WriteLine($"  Store  Dir  : {options.ResolveStoreDir()}");
        Console.WriteLine("  Press Ctrl+C to stop all services.");
        await app.RunAsync();
    }
}
