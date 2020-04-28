namespace SslTerm.Cmd
{
    using System;
    using System.Collections.Generic;
    using System.CommandLine;
    using System.CommandLine.Invocation;
    using System.IO;
    using System.Linq;
    using System.Text.Json;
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
            UpdateOptionsJson();
            InstallPackages();
            SetupServices();
        }

        private static void MakeDirs()
        {
            var dirs = new[]
            {
                Constants.Paths.Folders.MountPoint,
                Constants.Paths.Folders.Root,
                Constants.Paths.Folders.Bin,
                Constants.Paths.Folders.HaproxyData,
                Constants.Paths.Folders.HaproxyDataCerts,
                Constants.Paths.Folders.Services,
                Constants.Paths.Folders.SyncCertsData,
                Constants.Paths.Folders.SyncCertsDataGen,
                Constants.Paths.Folders.SyncCertsDataLocal,
            };
            foreach (var d in dirs)
            {
                Linux.Run.Execute("install", "-m", d.Mode, "-o", d.Owner, "-g", d.Group, "-d", d.Path);
            }
        }

        private static void UpdateOptionsJson()
        {
            var file = Constants.Paths.Files.OptionsJson;
            Dictionary<string, object> data;
            try
            {
                var existingJson = File.ReadAllText(file.Path);
                data = JsonSerializer.Deserialize<Dictionary<string, object>>(existingJson);
            }
            catch (IOException e)
            {
                Program.LOGGER.Debug("{f} -> {e}", file, e.Message);
                data = new Dictionary<string, object>();
            }

            var defaults = new Options();
            foreach (var opt in OptionsLoader<Options>.Props)
            {
                var key = OptionsSources.JsonData.NormalizeName(opt.Name);
                if (data.ContainsKey(key))
                {
                    continue;
                }

                data.Add(key, opt.GetValue(defaults));
            }

            var jsonOptions = new JsonSerializerOptions()
            {
                WriteIndented = true,
            };
            var outJson = JsonSerializer.Serialize(data, jsonOptions);
            File.WriteAllText(file.Path, outJson);
            file.FixPermissions();
            Program.LOGGER.Warn("configuration file @ {f}", file);
        }

        private static void SetupBin()
        {
            var argv0 = Linux.Argv0.Get();
            var location = Constants.Paths.Files.ExeLocation;
            var symlink = Constants.Paths.Files.Exe;

            Linux.Run.Execute("install", "-m", location.Mode, argv0, location.Path);
            Linux.Run.Execute("ln", "-f", "-s", location.Path, symlink.Path);
            symlink.FixPermissions();
        }

        private static void SetupServices()
        {
            var servicesFolder = Constants.Paths.Folders.Services;
            /* setup certificate sync process to run on interval */
            var unitFiles = new[]
            {
                new
                {
                    name = Constants.SystemdUnits.SyncCerts + ".service",
                    contents = Templates.RenderTemplate("sync-certs.service"),
                },
                new
                {
                    name = Constants.SystemdUnits.SyncCerts + ".timer",
                    contents = Templates.RenderTemplate("sync-certs.timer"),
                },
            };
            foreach (var unit in unitFiles)
            {
                string filename = servicesFolder + "/" + unit.name;
                File.WriteAllText(filename, unit.contents);
                Linux.Run.Execute("systemctl", "link", filename);
            }

            /* override the system's HAProxy installation */
            var haproxyOverride = servicesFolder + "/haproxy.conf";
            var overrideDest = Constants.SystemdUnits.HaproxyOverridePath;

            File.WriteAllText(
                haproxyOverride,
                Templates.RenderTemplate("haproxy.service"));
            Linux.Run.Execute("ln", "-f", "-s", haproxyOverride, overrideDest);

            /* update systemctl to pick up changes & enable the services */
            Linux.Run.Execute("systemctl", "daemon-reload");
            Linux.Run.Execute("systemctl", "enable", Constants.SystemdUnits.SyncCerts + ".timer");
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
            var checkCmd = new[] { "dpkg", "-l" }.Concat(pkgList).ToArray();

            var dpkgRes = Linux.Run.Execute((run) =>
            {
                run.Cmdline = checkCmd;
                run.ExitCodes = null;
            });
            if (dpkgRes == 0)
            {
                return;
            }

            /* on Debian services are started immediatly during install,
               to prevent it mask & unmask the service before running apt-get
            */
            Linux.Run.Execute("systemctl", "mask", "-f", Constants.SystemdUnits.Haproxy);
            Linux.Run.Execute("apt-get", "update", "-q");
            Linux.Run.Execute(installCmd.Concat(pkgList).ToArray());
            Linux.Run.Execute("systemctl", "unmask", Constants.SystemdUnits.Haproxy);
            Linux.Run.Execute("systemctl", "enable", Constants.SystemdUnits.Haproxy);
        }
    }
}