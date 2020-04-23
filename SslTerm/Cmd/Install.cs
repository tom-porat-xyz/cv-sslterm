namespace SslTerm.Cmd
{
    using System;
    using System.CommandLine;
    using System.CommandLine.Invocation;
    using System.IO;
    using System.Linq;
    using SslTerm.Config;

    /// <summary>
    /// Install command.
    ///
    /// Supports (and was tested) on `Ubuntu 18.04 Server`.
    ///
    /// Running this command requires root, and will perform the following:
    /// * create all the directories that will be used by this program's commands.
    /// * "install" this exe, by copying it to a known location.
    /// * run `apt-get` to install HAProxy and other tools that are needed.
    /// * register Systemd services that will call this application.
    ///
    /// After the installation, HAProxy will be present and enabled (but not running),
    /// and in addition to it:
    /// * a cron job that runs 'sync-certs' command on a regular interval.
    /// * 'prepare-haproxy' should be run before 'haproxy' service,
    ///   if it fails it will block 'haproxy' from running.
    ///
    /// Rebooting the machine, or calling `systemctl start haproxy` will start serving traffic,
    /// assuming everything is okay.
    ///
    /// To debug, use `journalctl` and `systemctl status` command on the relevant services.
    /// </summary>
    public static class Install
    {
        /// <summary>
        /// Gets the CLI library object for running this command.
        /// </summary>
        public static Command Cmd
        {
            get
            {
                var cmd = new Command("install");
                cmd.Description = "Setup this host to run HAProxy and this program";
                cmd.Handler = CommandHandler.Create(RunCommand);
                return cmd;
            }
        }

        /// <summary>
        /// Run this command.
        /// </summary>
        public static void RunCommand()
        {
            Linux.RootCheck.ThrowIfNotRoot();
            MakeDirs();
            SetupBin();
            SetupServices();
            InstallPackages();
        }

        private static void MakeDirs()
        {
            var dirs = new[]
            {
                Constants.DirMountCifs,
                Constants.DirRoot,

                Constants.DirBin,
                Constants.DirHaproxyFiles,
                Constants.DirServices,
                Constants.DirSyncCerts,

                Constants.DirHaproxyCerts,
                Constants.DirSyncCertsCopy,
                Constants.DirSyncCertsGen,
            };
            foreach (var d in dirs)
            {
                Linux.Run.Execute("install", "-d", d);
            }
        }

        private static void SetupBin()
        {
            var copyFrom = Linux.Argv0.Get();
            var copyTo = string.Format("{0}/{1}", Constants.DirBin, Constants.ProgramFileName);
            Linux.Run.Execute("install", "-m", "755", copyFrom, copyTo);
            Linux.Run.Execute("ln", "-f", "-s", copyTo, Constants.ProgramBinPath);
        }

        private static void SetupServices()
        {
            var unitFiles = new[]
            {
                new
                {
                    name = Constants.UnitPrepareHaproxy + ".service",
                    contents = Templates.RenderTemplate("prepare-haproxy.service"),
                },
                new
                {
                    name = Constants.UnitSyncCerts + ".service",
                    contents = Templates.RenderTemplate("sync-certs.service"),
                },
                new
                {
                    name = Constants.UnitSyncCerts + ".timer",
                    contents = Templates.RenderTemplate("sync-certs.timer"),
                },
            };
            foreach (var unit in unitFiles)
            {
                string filename = Constants.DirServices + "/" + unit.name;
                File.WriteAllText(filename, unit.contents);
                Linux.Run.Execute("systemctl", "link", filename);
            }

            Linux.Run.Execute("systemctl", "daemon-reload");
            Linux.Run.Execute("systemctl", "enable", Constants.UnitPrepareHaproxy);
            Linux.Run.Execute("systemctl", "enable", Constants.UnitSyncCerts + ".timer");
        }

        private static void InstallPackages()
        {
            var pkgList = new[]
            {
                "cifs-utils",
                "haproxy",
                "haproxy-doc",
                "openssl",
            };
            var installCmd = new[] { "apt-get", "install", "-y", "-q", "--no-install-recommends" };

            Linux.Run.Execute("systemctl", "mask", Constants.UnitHaproxy);
            Linux.Run.Execute("apt-get", "update", "-q");
            Linux.Run.Execute(installCmd.Concat(pkgList).ToArray());
            Linux.Run.Execute("systemctl", "unmask", Constants.UnitHaproxy);
            Linux.Run.Execute("systemctl", "enable", Constants.UnitHaproxy);
        }
    }
}