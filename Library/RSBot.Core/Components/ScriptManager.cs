using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RSBot.Core.Components.Scripting;
using RSBot.Core.Event;
using RSBot.Core.Objects;

namespace RSBot.Core.Components;

public class ScriptManager
{
    private static readonly object SyncRoot = new();
    private static int _generation;

    /// <summary>
    ///     Gets the initial directory
    /// </summary>
    public static string InitialDirectory => Path.Combine(Kernel.BasePath, "Data", "Scripts");

    /// <summary>
    ///     Gets or sets the file.
    /// </summary>
    /// <value>
    ///     The file.
    /// </value>
    public static string File { get; set; }

    /// <summary>
    ///     Gets or sets the commands.
    /// </summary>
    /// <value>
    ///     The commands.
    /// </value>
    public static string[] Commands { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="ScriptManager" /> is running.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    public static bool Running { get; set; }

    /// <summary>
    ///     Gets the command handlers.
    /// </summary>
    /// <value>The command handlers.</value>
    public static List<IScriptCommand> CommandHandlers { get; private set; }

    /// <summary>
    ///     Gets the index of the current line.
    /// </summary>
    /// <value>
    ///     The index of the current line.
    /// </value>
    public static int CurrentLineIndex { get; private set; }

    /// <summary>
    ///     Gets or sets the argument separator.
    ///     Modify this value in case of custom script syntax support
    /// </summary>
    /// <value>
    ///     The argument separator.
    /// </value>
    public static char ArgumentSeparator { get; set; } = ' ';

    public static bool Paused { get; private set; }

    public static void Initialize()
    {
        CommandHandlers = new List<IScriptCommand>(10);

        var type = typeof(IScriptCommand);
        var types = AppDomain
            .CurrentDomain.GetAssemblies()
            .SelectMany(s => s.GetTypes())
            .Where(p => type.IsAssignableFrom(p) && !p.IsInterface)
            .ToArray();

        foreach (var handler in types)
        {
            var instance = (IScriptCommand)Activator.CreateInstance(handler);

            CommandHandlers.Add(instance);
        }
    }

    /// <summary>
    ///     Loads the specified file.
    /// </summary>
    /// <param name="file">The file.</param>
    public static void Load(string file)
    {
        if (!System.IO.File.Exists(file))
        {
            Log.Notify($"Cannot load file [{file}] (File does not exist)!");
            return;
        }

        lock (SyncRoot)
        {
            // Flush any previous script completely before installing the new one.
            // Incrementing the generation fences off an older RunScript loop so it
            // cannot continue executing or clear the newly loaded script.
            _generation++;
            Running = false;
            Paused = false;
            CurrentLineIndex = 0;
            Commands = null;
            File = file;
            StopHandlers();
            Commands = System.IO.File.ReadAllLines(file);
        }

        EventManager.FireEvent("OnLoadScript");
    }

    /// <summary>
    ///     Loads the specified commands.
    /// </summary>
    /// <param name="commands">The commands.</param>
    public static void Load(string[] commands)
    {
        lock (SyncRoot)
        {
            _generation++;
            Running = false;
            Paused = false;
            CurrentLineIndex = 0;
            StopHandlers();
            Commands = commands;
        }

        EventManager.FireEvent("OnLoadScript");
    }

    private static void StopHandlers()
    {
        if (CommandHandlers == null)
            return;

        foreach (var handler in CommandHandlers)
            handler.Stop();
    }

    /// <summary>
    ///     Pauses the command execution.
    /// </summary>
    public static void Pause()
    {
        lock (SyncRoot)
        {
            Paused = true;
        }

        EventManager.FireEvent("OnPauseScript");
    }

    /// <summary>
    ///     Runs this instance.
    /// </summary>
    public static void RunScript(bool useNearbyWaypoint = true, bool ignoreBotRunning = false)
    {
        string[] commands;
        int generation;
        int lineIndex;

        lock (SyncRoot)
        {
            if (Commands == null || Commands.Length == 0)
            {
                LogScriptMessage("No script loaded.", 0, LogLevel.Warning);

                return;
            }

            if (Running && !Paused)
                return;

            Running = true;
            Paused = false;
            CurrentLineIndex = useNearbyWaypoint ? FindNearestMoveCommandLine() : 0;
            lineIndex = CurrentLineIndex;

            if (Commands == null || Commands.Length == 0 || Commands.Length < CurrentLineIndex)
            {
                Running = false;

                return;
            }

            commands = Commands;
            generation = ++_generation;
        }

        if (CurrentLineIndex != 0)
            Log.Debug($"[Script] Found nearby walk position at line #{CurrentLineIndex}");

        var error = false;
        foreach (var scriptLine in commands.Skip(lineIndex))
        {
            lock (SyncRoot)
            {
                if (
                    generation != _generation
                    || !Running
                    || Paused
                    || (!Kernel.Bot.Running && !ignoreBotRunning)
                )
                {
                    error = true;

                    break;
                }
            }

            Log.Debug($"[Script] Executing line #{CurrentLineIndex}");
            Log.Status("Running walk script");

            var arguments = scriptLine.Split(' ');
            var commandName = arguments.Length == 0 ? scriptLine : arguments[0];

            if (
                string.IsNullOrEmpty(commandName)
                || commandName.Trim().StartsWith("//")
                || commandName.Trim().StartsWith("#")
            )
                continue; //No command name given / empty line

            var handler = CommandHandlers.FirstOrDefault(h => h.Name == commandName);
            if (handler == null)
            {
                LogScriptMessage("No script command handler found.", CurrentLineIndex, LogLevel.Warning);

                continue; //No matching handler found for command
            }

            if (handler.IsBusy && Running && !Paused)
            {
                error = true;
                LogScriptMessage(
                    "The script command is still busy, stopping script execution.",
                    CurrentLineIndex,
                    LogLevel.Debug,
                    commandName
                );

                break;
            }

            EventManager.FireEvent("OnScriptStartExecuteCommand", handler, CurrentLineIndex);
            var executionResult = handler.Execute(arguments.Skip(1).ToArray());
            EventManager.FireEvent("OnScriptFinishExecuteCommand", handler, executionResult, CurrentLineIndex);

            lock (SyncRoot)
            {
                if (generation != _generation)
                {
                    error = true;

                    break;
                }

                if (executionResult == false)
                {
                    LogScriptMessage(
                        "The execution of the script command failed.",
                        CurrentLineIndex,
                        LogLevel.Warning,
                        commandName
                    );

                    continue;
                }

                CurrentLineIndex++;
                lineIndex = CurrentLineIndex;

                if (CurrentLineIndex > commands.Length - 1)
                    break;
            }
        }

        lock (SyncRoot)
        {
            if (generation != _generation || Paused)
                return;
        }

        Stop(error);
    }

    /// <summary>
    ///     Stops this instance.
    /// </summary>
    public static void Stop(bool error = false)
    {
        lock (SyncRoot)
        {
            _generation++;
            Running = false;
            Paused = false;
            CurrentLineIndex = 0;
            Commands = null;
            File = null;
            StopHandlers();
        }

        EventManager.FireEvent("OnFinishScript", error);
    }

    /// <summary>
    ///     A convenience function that returns all positions in the walk script.
    ///     Warning: This method is not extendable at the moment, that means that there can not be
    ///     a custom implementation of the "move" command. The move command currently always needs to have the arguments
    ///     XOffset, YOffset, ZOffset, XSector, YSector.
    /// </summary>
    /// <returns></returns>
    public static List<Position> GetWalkScript(int fromLine = 0)
    {
        var commands = Commands;
        if (commands == null)
            return new List<Position>();

        var walkCommands = commands.Skip(Math.Max(0, fromLine)).Where(c => c.Trim().StartsWith("move"));

        return walkCommands
            .Select(command => command.Split(ArgumentSeparator).Skip(1).ToArray())
            .Select(ParsePosition)
            .ToList();
    }

    /// <summary>
    ///     Parses the position from the given arguments.
    /// </summary>
    /// <param name="args">The arguments.</param>
    /// <returns></returns>
    private static Position ParsePosition(string[] args)
    {
        if (
            !float.TryParse(args[0], out var xOffset)
            || !float.TryParse(args[1], out var yOffset)
            || !float.TryParse(args[2], out var zOffset)
            || !byte.TryParse(args[3], out var xSector)
            || !byte.TryParse(args[4], out var ySector)
        )
            return default; //Invalid format

        return new Position(xSector, ySector, xOffset, yOffset, zOffset);
    }

    /// <summary>
    ///     Logs the script message.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="line">The line.</param>
    /// <param name="level">The level.</param>
    /// <param name="command">The command.</param>
    private static void LogScriptMessage(
        string message,
        int line,
        LogLevel level = LogLevel.Notify,
        string command = null
    )
    {
        if (command == null)
            command = "<none>";

        Log.Append(level, $"[Script] {message} (command={command}; line={line})");
    }

    /// <summary>
    ///     Finds the nearest walk command line.
    /// </summary>
    /// <returns></returns>
    private static int FindNearestMoveCommandLine()
    {
        var playerPos = Game.Player.Movement.Source;

        var line = -1;
        var moveCommands = new Dictionary<int, Position>();

        if (Commands == null)
            return 0;

        foreach (var command in Commands)
        {
            line++;

            if (
                command.Trim().StartsWith("//")
                || command.Trim().StartsWith("#")
                || !command.StartsWith("move")
                || string.IsNullOrWhiteSpace(command)
            )
                continue;

            var args = command.Split(ArgumentSeparator).Skip(1).ToArray();
            var curPos = ParsePosition(args);
            var distance = curPos.DistanceToPlayer();

            if (distance < 100 && !playerPos.HasCollisionBetween(curPos))
                moveCommands.Add(line, curPos);
        }

        return moveCommands.Count == 0 ? 0 : moveCommands.MinBy(c => c.Value.DistanceToPlayer()).Key;
    }
}
