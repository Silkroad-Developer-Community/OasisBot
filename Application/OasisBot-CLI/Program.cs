using System;

namespace RSBot.CLI;

internal static class Program
{
    private static int Main(string[] args)
    {
        return ManagerCli.RunAsync(args).GetAwaiter().GetResult();
    }
}
