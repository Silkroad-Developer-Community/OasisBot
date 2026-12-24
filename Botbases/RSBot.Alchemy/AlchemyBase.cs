using RSBot.Alchemy.Bot;
using RSBot.Alchemy.Subscriber;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Objects;
using RSBot.Core.Plugins;

namespace RSBot.Alchemy;

public class AlchemyBase : IBotbase
{
    public static bool IsActive => Kernel.Bot.Running && Kernel.Bot.Botbase.Name == "RSBot.Alchemy";

    public string Name => "RSBot.Alchemy";

    public Area Area => new();

    public void Start()
    {
        Globals.Botbase?.Start();

        Log.AppendFormat(LogLevel.Debug, "[Alchemy] Starting automated alchemy...");
    }

    public void Stop()
    {
        if (Globals.Botbase != null)
            Globals.Botbase.Stop();

        Log.AppendFormat(LogLevel.Debug, "[Alchemy] Stopped automated alchemy");
    }

    public void Register()
    {
        Initialize();

        Log.Debug("[Alchemy] Botbase registered to the kernel!");
    }

    public void Tick()
    {
        if (!AlchemyManager.IsFusing)
            Globals.Botbase.Tick();
    }

    public void Initialize()
    {
        AlchemyEventsSubscriber.Subscribe();
        Globals.Botbase = new Botbase();

        Log.AppendFormat(LogLevel.Notify, "[Alchemy] Initialized botbase");
    }
}
