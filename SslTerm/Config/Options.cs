namespace SslTerm.Config
{
    using System;

    /// <summary>
    /// Holds all configuration options for this program.
    /// </summary>
    public class Options
    {
        /*
         * Lazy global instance of this class & initialization logic.
         *
         * Get() method at the end of this class controls this variable.
         */
        private static Lazy<Options> lazyGlobal;

        static Options()
        {
            lazyGlobal = new Lazy<Options>(() =>
            {
                return new OptionsLoader<Options>()
                                .Load(new OptionsSources.JsonData(Constants.Paths.Files.OptionsJson.Path))
                                .Load(new OptionsSources.Env(EnvPrefix))
                                .Build();
            });
        }

        /// <summary>
        /// Gets a prefix string for environment variables loading, to ensure there are no collisions
        /// with other system environment variables.
        /// </summary>
        public static string EnvPrefix
        {
            get { return "SSLTERM"; }
        }

        /* ~~~~~ Start Options Declarations ~~~~~ */

        /// <summary>
        /// Gets or sets UNC name ("//server/share") of the certificate share, (for more info, run `man mount.cifs`).
        /// </summary>
        public string CifsUrl { get; set; }

        /// <summary>
        /// Gets or sets Username for connecting to the certificate share, (for more info, run `man mount.cifs`).
        /// </summary>
        public string CifsUser { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets Password for connecting to the certificate share, (for more info, run `man mount.cifs`).
        /// </summary>
        public string CifsPassword { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets Domain for connecting to the certificate share, (for more info, run `man mount.cifs`).
        /// </summary>
        public string CifsDomain { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets Mount option "vers=", protocol version, (for more info, run `man mount.cifs`).
        /// </summary>
        public string CifsVersion { get; set; } = "3";

        /// <summary>
        /// Gets or sets List of servers (format of "ADDRESS[:PORT]"), for HAProxy config 'backend app_servers' section.
        /// </summary>
        public string[] BackendServers { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether To use HTTP (true) or TCP (false) health check, for HAProxy config 'backend app_servers' section.
        /// </summary>
        public bool BackendHttpCheck { get; set; } = false;

        /// <summary>
        /// Gets or sets a value indicating whether To enable sticky session cookie, for HAProxy config 'backend app_servers' section.
        /// </summary>
        public bool BackendStickySessions { get; set; } = false;

        /// <summary>
        /// Gets or sets List of ports that HAProxy HTTP frontend will listen on, can be a list of ports, or ranges (e.g ["80", "8000-8005"]).
        /// </summary>
        public string[] ListenPortsHttp { get; set; } = new[] { "80" };

        /// <summary>
        /// Gets or sets List of ports that HAProxy HTTPS frontend will listen on, can be a list of ports, or ranges (e.g ["443", "4040-4060"]).
        /// </summary>
        public string[] ListenPortsHttps { get; set; } = new[] { "443" };

        /// <summary>
        /// Gets or sets List of servers (format of "ADDRESS[:PORT]"), for HAProxy config 'backend acme_challenge' section.
        /// </summary>
        public string[] SslChallengeServers { get; set; } = new string[0];

        /// <summary>
        /// Gets or sets a value indicating whether To use HTTP (true) or TCP (false) health check, for HAProxy config 'backend acme_challenge' section.
        /// </summary>
        public bool SslChallengeHttpCheck { get; set; } = false;

        /* ~~~~~ End Options Declarations ~~~~~ */

        /// <summary>
        /// Gets the global instance, holding the configuration values for this run.
        ///
        /// The configuration will be loaded once, and to it is possible to suppress loading the configuration,
        /// opting to receive a null value instead.
        /// </summary>
        /// <param name="noInit">suppress loading if not loaded.</param>
        /// <returns>Global instance holding configuration values.</returns>
        public static Options Get(bool noInit = false)
        {
            if (noInit && !lazyGlobal.IsValueCreated)
            {
                return null;
            }

            return lazyGlobal.Value;
        }
    }
}