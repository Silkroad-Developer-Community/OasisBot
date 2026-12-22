using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using RSBot.Core.Event;

namespace RSBot.Core.Plugins;

public class BotbaseManager
{
    /// <summary>
    ///     Gets the extension directory.
    /// </summary>
    /// <value>
    ///     The extension directory.
    /// </value>
    public string DirectoryPath => Path.Combine(Kernel.BasePath, "Data", "Bots");

    /// <summary>
    ///     Gets the extensions.
    /// </summary>
    /// <value>
    ///     The extensions.
    /// </value>
    public Dictionary<string, IBotbase> Bots { get; private set; }

    /// <summary>
    ///     Loads the assemblies.
    /// </summary>
    public bool LoadAssemblies()
    {
        if (Bots != null)
            return false;

        try
        {
            Bots = new Dictionary<string, IBotbase>();

            foreach (var file in Directory.GetFiles(DirectoryPath, "*.dll"))
            {
                var bots = GetExtensionsFromAssembly(file);

                foreach (var bot in bots)
                {
                    Bots[bot.Key] = bot.Value;
                    bot.Value.Register();
                }
            }

            EventManager.FireEvent("OnLoadBotbases");

            return true;
        }
        catch (Exception ex)
        {
            var logPath = Path.Combine(Kernel.BasePath, "Data", "Logs", "boot-error.log");
            Directory.CreateDirectory(Path.GetDirectoryName(logPath));
            File.WriteAllText(logPath, $"The botbase manager encountered a problem: \n{ex.Message} at {ex.StackTrace}");
            return false;
        }
    }

    /// <summary>
    ///     Gets the extensions from assembly.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <returns></returns>
    private static Dictionary<string, IBotbase> GetExtensionsFromAssembly(string file)
    {
        var bots = new Dictionary<string, IBotbase>();

        try
        {
            var assembly = LoadExtensionAssembly(file);
            var types = assembly.GetTypes();

            foreach (var type in types.Where(t => t.IsPublic && !t.IsAbstract))
            {
                if (!typeof(IBotbase).IsAssignableFrom(type))
                    continue;

                var bot = (IBotbase)Activator.CreateInstance(type);
                bots[bot.Name] = bot;
            }
        }
        catch
        {
            /* ignore, it's an invalid botbase */
        }

        return bots;
    }

    /// <summary>
    ///     Loads an extension assembly, reusing one with the same identity that is
    ///     already loaded (a dependency copied next to the extensions would otherwise
    ///     make Assembly.LoadFrom throw "Assembly with same name is already loaded").
    /// </summary>
    private static Assembly LoadExtensionAssembly(string file)
    {
        var name = AssemblyName.GetAssemblyName(file);
        var loaded = AppDomain
            .CurrentDomain.GetAssemblies()
            .FirstOrDefault(assembly => AssemblyName.ReferenceMatchesDefinition(assembly.GetName(), name));
        return loaded ?? Assembly.LoadFrom(file);
    }
}
