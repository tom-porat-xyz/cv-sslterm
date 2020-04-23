namespace SslTerm
{
    using System.CommandLine;
    using System.CommandLine.Builder;
    using System.CommandLine.Help;
    using System.CommandLine.Parsing;
    using SslTerm.Cmd;

    /// <summary>
    /// Holds the entrypoint + logic for building the CLI and global logger.
    /// </summary>
    public class Program
    {
        /// <summary>
        /// A simple NLOG global logger, use it for logging.
        /// </summary>
        public static readonly NLog.Logger LOGGER;

        static Program()
        {
            LOGGER = InitLogger();
        }

        /// <summary>
        /// Entrypoint for this CLI application.
        /// </summary>
        /// <param name="args">args.</param>
        /// <returns>
        /// System exit code.
        /// </returns>
        public static int Main(string[] args)
        {
            return BuildCli().Build().Invoke(args);
        }

        private static CommandLineBuilder BuildCli()
        {
            var root = new RootCommand();
            root.Name = "sslterm";
            root.Description = "Manages an installation of HAProxy for SSL termination";

            root.AddCommand(Install.Cmd);
            root.AddCommand(PrepareHaproxy.Cmd);
            root.AddCommand(SyncCerts.Cmd);

            var builder = new CommandLineBuilder(root)
                .UseDefaults()
                .UseHelpBuilder((ctx) =>
                {
                    return new CustomHelp(ctx.Console);
                })
                .UseExceptionHandler((e, ctx) =>
                {
                    LOGGER.Fatal(e.GetBaseException());
                    ctx.ResultCode = 1;
                });

            return builder;
        }

        /// <summary>
        /// Apply global configuration to NLog lib.
        ///
        /// Just dump the message to the console,
        /// when running as systemd service, app name/timestamps/etc will be added automatically.
        /// </summary>
        private static NLog.Logger InitLogger()
        {
            var loggerTarget = new NLog.Targets.ColoredConsoleTarget() { EnableAnsiOutput = true };
            loggerTarget.Layout = new NLog.Layouts.SimpleLayout("${message} ${exception:format=tostring}");
            var loggerConfig = new NLog.Config.LoggingConfiguration();
            loggerConfig.AddRuleForAllLevels(loggerTarget);
            NLog.LogManager.Configuration = loggerConfig;

            var logger = NLog.LogManager.GetLogger(string.Empty);
            return logger;
        }

        /// <summary>
        /// Subclass it from System.Commandline lib, so we could add more information to the help.
        /// </summary>
        internal class CustomHelp : HelpBuilder
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="CustomHelp"/> class.
            /// </summary>
            /// <param name="console">console.</param>
            /// <param name="columnGutter">columnGutter.</param>
            /// <param name="indentationSize">indentationSize.</param>
            /// <param name="maxWidth">maxWidth.</param>
            public CustomHelp(IConsole console, int? columnGutter = null, int? indentationSize = null, int? maxWidth = null)
                : base(console, columnGutter, indentationSize, maxWidth)
            {
            }

            /// <inheritdoc />
            public override void Write(ICommand command)
            {
                base.Write(command);

                // this.Console.Out.Write("\n");
                // this.Console.Out.Write(OptionsLoader<Options>.Describe());
            }
        }
    }
}
