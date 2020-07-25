namespace SslTerm.Cmd
{
    using System.CommandLine;
    using System.CommandLine.Invocation;
    using System.IO;
    using SslTerm.Config;

    /// <summary>PrepareHaproxy command.</summary>
    public static class PrepareHaproxy
    {
        /// <summary>Gets the CLI library object for running this command.</summary>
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

        /// <summary>Run this command.</summary>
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
        }

        private static void CreateDhParams()
        {
            // the docs suggest using ephermal DH parameters (in this case per host),
            // this function will generate it if needed.
            //
            // https://cbonte.github.io/haproxy-dconv/1.8/configuration.html#3.1-ssl-dh-param-file
            //
            // the `-dsaparam` really improves cold-start times,
            // and should pose no risks as it is intended for this use case of epehrmal parameters.
            //
            // https://www.openssl.org/docs/man1.1.1/man1/dhparam.html#OPTIONS
            var dhfile = Constants.Paths.Files.HaproxyDhParams;

            if (!FileExists(dhfile.Path))
            {
                Program.LOGGER.Warn("creating new DH parameters.");
                Linux.Run.Execute("openssl", "dhparam", "-dsaparam", "-out", dhfile.Path, "2048");
            }

            dhfile.FixPermissions();

            Program.LOGGER.Info("DH parameters: {dhfile}", dhfile);
        }

        private static void CreateDefaultCert()
        {
            var crtfile = Constants.Paths.Files.HaproxyDefaultCert;
            if (!FileExists(crtfile.Path))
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

        private static bool FileExists(string fileName)
        {
            var info = new FileInfo(fileName);
            return info.Exists && info.Length > 0;
        }
    }
}