using System;
using System.Globalization;
using System.Linq;
using System.Text;
using CommandLine;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Worker;

namespace RSBot;

internal static class Program
{
    public class CommandLineOptions
    {
        [Option('p', "profile", Required = false, HelpText = "Set the profile name to use.")]
        public string Profile { get; set; }

        [Option('a', "account", Required = false, HelpText = "Set the account name to use.")]
        public string Account { get; set; }

        [Option('c', "character", Required = false, HelpText = "Set the character name to use.")]
        public string Character { get; set; }
    }

    private static void Main(string[] args)
    {
        //CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        // We need "." instead of "," while saving float numbers
        // Also client data is "." based float digit numbers
        CultureInfo.CurrentCulture = new CultureInfo("en-US");

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        if (args.Length == 0)
            return;

        if (!args[0].Equals("--worker", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("OasisBot is a manager-controlled worker. Start OasisBot-Manager instead.");
            Environment.ExitCode = 2;
            return;
        }

        Environment.ExitCode = WorkerHost.Run(args.Skip(1).ToArray());
    }

    internal static void RunOptions(CommandLineOptions options)
    {
        if (!string.IsNullOrEmpty(options.Profile))
        {
            var profile = options.Profile;
            if (!ProfileManager.ProfileExists(profile))
                throw new InvalidOperationException($"Profile '{profile}' was not found in Profiles.json.");

            ProfileManager.SetSelectedProfile(profile);

            ProfileManager.IsProfileLoadedByArgs = true;
            Log.Debug($"Selected profile by args: {profile}");

            if (!string.IsNullOrEmpty(options.Account))
            {
                var account = options.Account;
                ProfileManager.SelectedAccount = account;
                Log.Debug($"Selected account by args: {account}");

                if (!string.IsNullOrEmpty(options.Character))
                {
                    var character = options.Character;
                    ProfileManager.SelectedCharacter = character;
                    Log.Debug($"Selected character by args: {character}");
                }
            }
        }
    }
}
