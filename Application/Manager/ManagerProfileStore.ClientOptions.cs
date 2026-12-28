using System;
using System.Collections.Generic;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    public static (bool Enabled, uint KeyCode) GetClientConsoleKeyOptions(string clientName)
    {
        var name = ValidateClientName(clientName);
        lock (SyncRoot)
        {
            var client = ReadCatalog()
                .Clients.Find(existing =>
                    string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)
                ) ?? throw new KeyNotFoundException($"Client '{name}' was not found.");
            return (client.ConsoleKeyEmulation, client.ConsoleKeyCode == 0 ? 123u : client.ConsoleKeyCode);
        }
    }

    public static (bool Enabled, uint KeyCode) SaveClientConsoleKeyOptions(
        string clientName,
        bool? enabled,
        uint? keyCode
    )
    {
        var name = ValidateClientName(clientName);
        if (keyCode.HasValue && keyCode.Value > byte.MaxValue)
            throw new ArgumentException("Console emulation key code must be between 0 and 255.");

        lock (SyncRoot)
        {
            var catalog = ReadCatalog();
            var client = catalog.Clients.Find(existing =>
                string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)
            ) ?? throw new KeyNotFoundException($"Client '{name}' was not found.");

            if (enabled.HasValue)
                client.ConsoleKeyEmulation = enabled.Value;
            if (keyCode.HasValue)
                client.ConsoleKeyCode = keyCode.Value == 0 ? 123u : keyCode.Value;

            WriteCatalog(catalog);
            return (client.ConsoleKeyEmulation, client.ConsoleKeyCode);
        }
    }
}
