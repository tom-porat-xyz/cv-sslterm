namespace SslTerm.Config
{
    using System.Reflection;

    /// <summary>
    /// Holds configuration that cant be changed.
    ///
    /// It is mostly filesystem paths for the host/installation.
    /// </summary>
    public class Constants
    {
        /// <summary>Program (this executable) real name/linux name/command path.</summary>
        public class ProgramNames
        {
            private static readonly AssemblyName A = typeof(Program).Assembly.GetName();

            /// <summary>Gets Exe name for this program (lowercase name).</summary>
            public static string Name { get; } = A.Name.ToLower();

            /// <summary>Gets Filename for this program (name + version).</summary>
            public static string FileName { get; } = string.Format(A.Name + "-" + A.Version);
        }

        /// <summary>Systemd Unit names.</summary>
        public class SystemdUnits
        {
            /// <summary>Name of the service installed by `apt-get install haproxy`.</summary>
            public static readonly string Haproxy = "haproxy";

            /// <summary>Name of the service that calls to this app and runs 'sync-certs' command.</summary>
            public static readonly string SyncCerts = string.Format("{0}-sync-certs", ProgramNames.Name);

            /// <summary>Minimum interval in minutes to run 'sync-certs'.</summary>
            public static readonly int SyncCertsTimer = 2;

            /// <summary>Maximum random interval in minutes, to add on top of the minimum interval. </summary>
            public static readonly int SyncCertsTimerRandom = 3;

            /// <summary>Path to where to place a drop-in override file for the system's HAProxy service.</summary>
            public static readonly string HaproxyOverridePath = string.Format("/etc/systemd/system/{0}.service", Haproxy);
        }

        /// <summary>Filesystem locations used by the program.</summary>
        public class Paths
        {
            /// <summary>Holds path objects for all directories that are managed by this program.</summary>
            public class Folders
            {
                /// <summary>Mount target for sync-certs where the share will be mounted.</summary>
                public static readonly P MountPoint = new P("/mnt/certs-share");

                /// <summary>Root directory most of the files will be placed.</summary>
                public static readonly P Root = new P("/opt/" + ProgramNames.Name) { Mode = "775" };

                /// <summary>Root directory most of the files will be placed.</summary>
                public static readonly P Bin = new P(Root + "/bin") { Mode = "755" };

                /// <summary>Anything that will be used by the system's HAProxy service.</summary>
                public static readonly P HaproxyData = new P(Root + "/data-haproxy");

                /// <summary>Holds .pem files for HAProxy to serve.</summary>
                public static readonly P HaproxyDataCerts = new P(HaproxyData + "/certs");

                /// <summary>Holds systemd service files for this program services.</summary>
                public static readonly P Services = new P(Root + "/services") { Mode = "755" };

                /// <summary>Anything that will be used by 'sync-certs' command.</summary>
                public static readonly P SyncCertsData = new P(Root + "/data-sync-certs");

                /// <summary>A Local copy of the CIFS share, so directory listing be fast.</summary>
                public static readonly P SyncCertsDataLocal = new P(SyncCertsData + "/local");

                /// <summary>Holds .pem files to be written by 'sync-certs' while it is running.</summary>
                public static readonly P SyncCertsDataGen = new P(SyncCertsData + "/gen");
            }

            /// <summary>Holds path objects for all files that are managed by this program.</summary>
            public class Files
            {
                /// <summary>Where the exe will be installed on the system.</summary>
                public static readonly P Exe = new P("/usr/local/bin/" + ProgramNames.Name) { Mode = "755" };

                /// <summary><see cref="Exe"/> is a symlink, this is where the binary will be located.</summary>
                public static readonly P ExeLocation = new P(Folders.Bin + "/" + ProgramNames.FileName) { Mode = "755" };

                /// <summary>Config file for this program.</summary>
                public static readonly P OptionsJson = new P(Folders.Root + "/options.json") { Mode = "660" };

                /// <summary>Contains CIFS credentials, used in the mount command of 'sync-certs'.</summary>
                public static readonly P SyncCertsCifsCreds = new P(Folders.SyncCertsData + "/cifs-credentials.conf") { Mode = "440" };

                /// <summary>Configuration file for HAProxy.</summary>
                public static readonly P HaproxyConfig = new P(Folders.HaproxyData + "/haproxy.cfg") { Mode = "660" };

                /// <summary>Default SSL certificate, created by 'prepare-haproxy'.</summary>
                public static readonly P HaproxyDefaultCert = new P(Folders.HaproxyData + "/default.pem") { Mode = "600" };

                /// <summary>Ephermal dhparams, created by 'prepare-haproxy'.</summary>
                public static readonly P HaproxyDhParams = new P(Folders.HaproxyData + "/dhparams.pem") { Mode = "660" };
            }

            /// <summary>Helper class to represent a path on the local file system.</summary>
            public class P
            {
                /// <summary>Initializes a new instance of the <see cref="P"/> class.</summary>
                /// <param name="path">the path.</param>
                public P(string path)
                {
                    this.Path = path;
                }

                /// <summary>Gets full path to the file/directory.</summary>
                public string Path { get; }

                /// <summary>Gets or sets the permissions for the file/directory.</summary>
                public string Mode { get; set; } = "750";

                /// <summary>Gets or sets username that owns the file/directory.</summary>
                public string Owner { get; set; } = "root";

                /// <summary>Gets or sets group name that owns the file/directory.</summary>
                public string Group { get; set; } = "sudo";

                /// <summary>Runs chown and chmod on this path so it match the requested owner/group/mode.</summary>
                public void FixPermissions()
                {
                    var output = new System.IO.StringWriter();
                    Linux.Run.Execute(
                        (opts) =>
                        {
                            opts.LogCmdline = false;
                            opts.Stdout = output;
                            opts.Stderr = output;
                            opts.Cmdline = new string[] { "chown", string.Format("{0}:{1}", this.Owner, this.Group), this.Path };
                        });
                    Linux.Run.Execute(
                        (opts) =>
                        {
                            opts.LogCmdline = false;
                            opts.Stdout = output;
                            opts.Stderr = output;
                            opts.Cmdline = new string[] { "chmod", this.Mode, this.Path };
                        });
                }

                /// <inheritdoc />
                public override string ToString()
                {
                    return this.Path;
                }
            }
        }
    }
}