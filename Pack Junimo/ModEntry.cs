using StardewModdingAPI;
using PackJunimo.Services;

namespace PackJunimo;

public sealed class ModEntry : Mod
{
    private ModConfig Config { get; set; } = new();
    private SpiritRingService? SpiritRingService { get; set; }

    public override void Entry(IModHelper helper)
    {
        this.Config = helper.ReadConfig<ModConfig>();
        this.SpiritRingService = new SpiritRingService(helper, this.Monitor, this.Config);
        this.SpiritRingService.Register();

        this.Monitor.Log(helper.Translation.Get("log.initialized").ToString(), LogLevel.Info);
    }
}
