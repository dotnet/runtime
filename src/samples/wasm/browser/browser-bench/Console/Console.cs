// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.CommandLine;
using System.Threading.Tasks;

namespace Sample
{
    public partial class Test
    {
        internal const string AssemblyName = "Wasm.Console.Bench.Sample";
        static string tasksArg;

        private static RootCommand CreateCommand()
        {
            var jsonResultsOption = new Option<bool>("--json-results", "-j")
            {
                Description = "Print full results in JSON format"
            };
            var tasksOption = new Option<string>("--tasks", "-t")
            {
                Description = "Filter comma-separated tasks and measurements matching TASK[:REGEX][,TASK[:REGEX],...]."
            };
            var command = new RootCommand("Simple WebAssembly benchmark")
            {
                TreatUnmatchedTokensAsErrors = false
            };
            command.Options.Add(jsonResultsOption);
            command.Options.Add(tasksOption);
            command.SetAction(async (result, _) =>
            {
                if (result.UnmatchedTokens.Count > 0)
                    return await command.Parse(["--help"]).InvokeAsync().ConfigureAwait(false);

                JsonResults = result.GetValue(jsonResultsOption);
                tasksArg = result.GetValue(tasksOption);
                return await RunAsync().ConfigureAwait(false);
            });
            return command;
        }

        public static Task<int> Main(string[] args) => CreateCommand().Parse(args).InvokeAsync();

        private static async Task<int> RunAsync()
        {
            if (tasksArg != null)
                SetTasks(tasksArg);

            string output;

            Instance.formatter = new PlainFormatter();
            Instance.tasks.RemoveAll(t => t.BrowserOnly);

            if (Instance.tasks.Count < 1)
            {
                Console.WriteLine("No task(s) to run");
                Environment.Exit(0);
            }

            do
            {
                output = await Instance.RunTasks();
                Console.Write(output);
            } while (!string.IsNullOrEmpty(output));

            return 0;
        }
    }
}
