namespace SslTerm.Cmd
{
    using System.IO;
    using SslTerm.Config;

    public static class PrepareHaproxy
    {
        public static void DoPrepare()
        {
            Options.Get();
            CreateDhParams();
            CreateDefaultCert();
            ConfigureHaproxy();
        }

        private static void ConfigureHaproxy()
        {
            File.WriteAllText(
                Constants.FileHaproxyConf,
                Templates.RenderTemplate("haproxy.cfg")
            );
            File.WriteAllText(
                "/etc/default/haproxy",
                Templates.RenderTemplate("etc-default-haproxy")
            );
        }

        private static void CreateDhParams()
        {
            // the docs suggest using ephermal DH parameters (in this case per host),
            // this function will generate it if needed.
            //
            // https://cbonte.github.io/haproxy-dconv/1.8/configuration.html#3.1-ssl-dh-param-file
            var dhfile = Constants.FileHaproxyDhParam;
            if (!File.Exists(dhfile))
            {
                Program.LOGGER.Warn("creating new DH parameters, it WILL take some time (~30-60 seconds)");
                Linux.Run.Execute("openssl", "dhparam", "-out", dhfile, "2048");
            }
            Program.LOGGER.Info("DH parameters: {dhfile}", dhfile);
        }

        private static void CreateDefaultCert()
        {
            var crtfile = Constants.FileHaproxyDefaultCert;
            if (!File.Exists(crtfile))
            {
                Program.LOGGER.Warn("creating new default certificate (self-signed)");
                Linux.Run.Execute(
                    "openssl", "req", "-x509",
                    "-days", "365",
                    "-subj", "/CN=' '",
                    "-newkey", "rsa:2048", "-nodes",
                    "-keyout", crtfile,
                    "-out", crtfile
                );
            }
            Program.LOGGER.Info("default certificate: {crtfile}", crtfile);
        }
    }
}