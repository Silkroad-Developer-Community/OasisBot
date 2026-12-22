# Manager Plugins

Manager plugins can add dashboard views and backend API routes without editing the manager source.

## Folder layout

Place each plugin in its own folder under `Build/Data/ManagerPlugins/<plugin-id>/`:

```
Data/ManagerPlugins/MyPlugin/
  plugin.json                  (optional if the folder has exactly one plugin DLL)
  MyPlugin.dll                 (references OasisBot-Manager.dll for the contracts)
  wwwroot/
    view.js                    (ES module loaded by the dashboard)
    view.css                   (optional styles)
```

`plugin.json` can select the entry assembly explicitly:

```json
{
  "assembly": "MyPlugin.dll"
}
```

You can also use `"assemblies": ["A.dll", "B.dll"]`.

## Backend contract

Plugin DLLs reference `OasisBot-Manager.dll` and implement `RSBot.Manager.Plugins.IManagerPlugin`:

```csharp
using RSBot.Manager.Plugins;

public sealed class MyPlugin : IManagerPlugin
{
    public string Id => "my-plugin"; // lowercase letters, digits, '.', '_', '-'
    public string Name => "My Plugin";
    public string Version => "1.0.0";

    public void Initialize(IManagerPluginHost host)
    {
        host.RegisterView(new ManagerPluginView
        {
            Id = "main",
            Title = "My Plugin",
            Icon = "puzzle", // Lucide icon name
            Order = 1000,
            Script = "view.js",
            Styles = new[] { "view.css" }
        });

        host.MapGet("/v1/plugins/my-plugin/ping", request =>
            ManagerPluginResponse.Json(new { pong = true }));
    }
}
```

Plugin API routes must start with `/v1/plugins/<plugin-id>/`. The host also exposes helpers for:

- `GetProfiles`, `ResolveProfile`, `GetProfileDirectory`, `GetProfilePluginDirectory`
- `GetSelectedCharacter`, `GetSessionId`
- `SendWorkerCommandAsync(profile, command)`
- `SendWorkerCommandToSessionAsync(sessionId, command)`
- `ExecuteWorkerPythonAsync(profile, source)`
- `LogInfo`, `LogError`

Plugin files can be stored per profile with `host.GetProfilePluginDirectory(profile)`.

## Frontend view contract

Each registered view loads its `Script` as an ES module. Export `mount(context)`:

```js
export function mount({
  container,
  view,
  api,
  state,
  helpers,
  profile,
  session,
}) {
  container.textContent = `Hello ${profile || "world"}`;

  return {
    async refresh(context) {
      // called when the view is opened, profile changes, or periodic refresh runs
    },
    unmount() {
      // optional cleanup
    },
  };
}
```

The context also provides `helpers` (`createIcon`, `createTextElement`, `refreshIcons`, `setMessage`) and the manager `api` client. The dashboard automatically adds the nav button, creates the view section, injects styles, and refreshes the view while active.

## Worker commands

To add custom worker commands, implement `RSBot.Core.Plugins.IWorkerCommandHandler` in a worker plugin under `Data/Plugins`:

```csharp
public sealed class MyWorkerCommands : IWorkerCommandHandler
{
    public bool CanHandleWorkerCommand(string command) =>
        command.StartsWith("my-plugin:", StringComparison.OrdinalIgnoreCase);

    public Task<WorkerCommandResult> HandleWorkerCommandAsync(
        string command,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(new WorkerCommandResult { Data = new { ok = true } });
    }
}
```

Then call it from the manager plugin with `await host.SendWorkerCommandAsync(profile, "my-plugin:something")`.
