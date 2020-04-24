namespace SslTerm.Cmd
{
    using System.CommandLine;
    using System.CommandLine.Invocation;
    using System.IO;
    using SslTerm.Config;

    /// <summary>
    /// PrepareHaproxy command.
    ///
    /// It should run at least once before HAProxy is started.
    ///
    /// Generates a new config for HAProxy,
    /// the configuration is intended for SSL termination, and it has some knobs to adjust it.
    ///
    /// The configuration is placed in a new file ('/etc/haproxy/haproxy.cfg' remains unchanged),
    /// use '/etc/default/haproxy' to point HAProxy's systemd service to the custom config file.
    /// </summary>
    public static class PrepareHaproxy
    {
        /// <summary>
        /// Gets the CLI library object for running this command.
        /// </summary>
        public static Command Cmd
        {
            get
            {
                var cmd = new Command("prepare-haproxy");
                cmd.Description = "Generate configuration for HAProxy";
                cmd.Handler = CommandHandler.Create(RunCommand);
                return cmd;
            }
        }

        /// <summary>
        /// Run this command.
        /// </summary>
        public static void RunCommand()
        {
            Options.Get();
            CreateDhParams();
            CreateDefaultCert();
            ConfigureHaproxy();
        }

        private static void ConfigureHaproxy()
        {
            var cfgfile = Constants.Paths.Files.HaproxyConfig;
            File.WriteAllText(
                cfgfile.Path,
                Templates.RenderTemplate("haproxy.cfg"));
            cfgfile.FixPermissions();

            File.WriteAllText(
                "/etc/default/haproxy",
                Templates.RenderTemplate("etc-default-haproxy"));
        }

        private static void CreateDhParams()
        {
            // the docs suggest using ephermal DH parameters (in this case per host),
            // this function will generate it if needed.
            //
            // https://cbonte.github.io/haproxy-dconv/1.8/configuration.html#3.1-ssl-dh-param-file
            var dhfile = Constants.Paths.Files.HaproxyDhParams;
            if (!File.Exists(dhfile.Path))
            {
                Program.LOGGER.Warn("creating new DH parameters, it WILL take some time (~30-60 seconds)");
                Linux.Run.Execute("openssl", "dhparam", "-out", dhfile.Path, "2048");
            }

            dhfile.FixPermissions();

            Program.LOGGER.Info("DH parameters: {dhfile}", dhfile);
        }

        private static void CreateDefaultCert()
        {
            var crtfile = Constants.Paths.Files.HaproxyDefaultCert;
            if (!File.Exists(crtfile.Path))
            {
                Program.LOGGER.Warn("creating new default certificate (self-signed)");
                Linux.Run.Execute(
                    "openssl", "req", "-x509",
                    "-days", "365",
                    "-subj", "/CN=' '",
                    "-newkey", "rsa:2048", "-nodes",
                    "-keyout", crtfile.Path,
                    "-out", crtfile.Path);
            }

            crtfile.FixPermissions();
            Program.LOGGER.Info("default certificate: {crtfile}", crtfile);
        }
    }
}