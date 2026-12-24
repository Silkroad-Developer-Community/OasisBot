using System;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;

namespace RSBot.General;

public class StartClientCommand : ICLICommand
{
    public string Name => "start-client";
    public string Description => "Starts the Silkroad client.";

    public void Execute(string[] args)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                if (await GeneralPlugin.Instance.Manager.StartClientAsync().ConfigureAwait(false))
                    Log.Notify("Client started");
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to start client: {ex.Message}");
            }
        });
    }
}

public class StartClientlessCommand : ICLICommand
{
    public string Name => "start-clientless";
    public string Description => "Starts a clientless session.";

    public void Execute(string[] args)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await GeneralManager.StartClientlessAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to start clientless session: {ex.Message}");
            }
        });
    }
}

public class AttachClientCommand : ICLICommand
{
    public string Name => "attach-client";
    public string Description => "Attaches a game client to the current clientless session.";

    public void Execute(string[] args)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await GeneralManager.AttachClientAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to attach client: {ex.Message}");
            }
        });
    }
}

public class GoClientlessCommand : ICLICommand
{
    public string Name => "go-clientless";
    public string Description => "Switches the current client session to clientless.";

    public void Execute(string[] args)
    {
        GeneralManager.GoClientless();
    }
}

public class ShowClientCommand : ICLICommand
{
    public string Name => "show";
    public string Description => "Shows the Silkroad client.";

    public void Execute(string[] args)
    {
        ClientManager.SetVisible(true);
    }
}

public class HideClientCommand : ICLICommand
{
    public string Name => "hide";
    public string Description => "Hides the Silkroad client.";

    public void Execute(string[] args)
    {
        ClientManager.SetVisible(false);
    }
}
