using System;

namespace ExtraTool;

internal static class Program
{
    static int Main(string[] args) => ExtraCommands.Run(args, Console.Out);
}
