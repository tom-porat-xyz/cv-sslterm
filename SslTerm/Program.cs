

/*
    Entrypoint for the application.

    - sets up global logging to print logs to console.

    - builds a CLI with subcommands,
      subcommands are manually mapped to static functions on the various SslTerm.Cmd classes.

    - runs the command returns an exit code
*/
namespace SslTerm
{
    using System;
    using System.Collections.Generic;
    using System.CommandLine;
    using System.CommandLine.Invocation;
    using SslTerm.Cmd;

    public class Program
    {
        public static int Main(string[] args)
        {
            var rootcmd = buildCli();
            return rootcmd.Invoke(args);
        }

        private static NLog.Logger logger;
        public static NLog.Logger LOGGER
        {
            get
            {
                if (logger != null)
                {
                    return logger;
                }

                /*
                    apply global configuration to NLog lib.

                    print to console,
                    it will be captured by the system, so timestamps and program name will be added there,
                    no need to put it here.

                    for simplicity the logger name is not show,
                    this allows to use a single Logger for the entire using this static property.
                */
                var loggerTarget = new NLog.Targets.ColoredConsoleTarget() { EnableAnsiOutput = true };
                loggerTarget.Layout = new NLog.Layouts.SimpleLayout("${message} ${exception:format=tostring}");
                var loggerConfig = new NLog.Config.LoggingConfiguration();
                loggerConfig.AddRuleForAllLevels(loggerTarget);
                NLog.LogManager.Configuration = loggerConfig;

                logger = NLog.LogManager.GetLogger(string.Empty);
                return logger;
            }
        }

        private static RootCommand buildCli()
        {
            var rootcmd = new RootCommand()
            {
                new Option<bool>(
                    new[] { "-q", "--quiet" },
                    getDefaultValue: () => false,
                    description: "Reduce log output"
                ),
                new Command(
                    "install",
                    "Install HAProxy and this program on the current machine"
                )
                {
                },
                new Command(
                    "sync-certs",
                    "Copy certificates from the share, feed them to HAProxy"
                )
                {
                },
                new Command(
                    "prepare-haproxy",
                    "Generate HAProxy config and run validations"
                )
                {
                },
            };
            rootcmd.Description = @"
                Wraps HAProxy to provide a SSL termination service.
            ";

            var commandHandlers = new Dictionary<string, Action> {
                { "install", Install.DoInstall },
                { "sync-certs", SyncCerts.DoSyncCerts },
                { "prepare-haproxy", PrepareHaproxy.DoPrepare },

            };
            foreach (var cmdName in commandHandlers.Keys)
            {
                var cmdObj = (Command)rootcmd.Children[cmdName];
                cmdObj.Handler = RunCommand(commandHandlers[cmdName]);
            }

            return rootcmd;
        }

        private static ICommandHandler RunCommand(Action cmd)
        {
            Func<int> run = () =>
            {
                try
                {
                    cmd.Invoke();
                    return 0;
                }
                catch (System.Exception e)
                {
                    Program.LOGGER.Fatal(e);
                    return 1;
                }
            };
            return CommandHandler.Create(run);
        }
    }
}
