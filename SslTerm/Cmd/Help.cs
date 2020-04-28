namespace SslTerm.Cmd
{
    using System;
    using System.Collections.Generic;
    using System.CommandLine;
    using System.CommandLine.Invocation;
    using System.Linq;
    using System.Text;
    using System.Text.Json;
    using System.Text.RegularExpressions;
    using LoxSmoke.DocXml;
    using SslTerm.Config;

    /// <summary>Help Command.</summary>
    public static class Help
    {
        /// <summary>Gets the CLI library object for running this command.</summary>
        public static Command Cmd
        {
            get
            {
                var cmd = new Command("help");
                cmd.Description = "Print verbose info about configuration and the commands";
                cmd.Handler = CommandHandler.Create(RunCommand);
                return cmd;
            }
        }

        /// <summary>Run this command.</summary>
        public static void RunCommand()
        {
            PrintDescription();
            PrintConfiguration();
        }

        private static void PrintDescription()
        {
            Print(0, "About");
            Print(
                indent: 1,
                "Manages an installation of HAProxy.",
                string.Empty,
                "It is responsible for:",
                "1. configuring a local HAProxy instance, accepting simple variables, and generating a valid config file.",
                "2. running periodic synchronization where SSL certificates are pulled from a central location to the machine.",
                string.Empty,
                "The program is self installing, so it reduces the need for a complex CM solution (like Ansible/Chef).",
                "It is intended to run with multiple instances behind a load balancer, passing traffic to application servers.",
                string.Empty,
                "In addition there are some configuration options to support different scenarios, such as accepting Lets Encrypt challenges and others...",
                string.Empty);
            Print(indent: 1, "Installation");
            Print(
                indent: 2,
                "Tested on Ubuntu 18.04, although it may work or require minimal adjustments to support other Debian based distros",
                string.Empty,
                "This program should be built into a single executable.",
                "With the executable anywhere on the target host, run the 'install' command (`./SslTerm install`).",
                string.Empty,
                "Running the command will:",
                string.Format("* create directory tree at: `{0}`", Constants.Paths.Folders.Root),
                string.Format("* create (an unmounted) mount point at: `{0}`", Constants.Paths.Folders.MountPoint),
                string.Format("* copy the exe and register it as a global command `{0}`", Constants.ProgramNames.Name),
                string.Format("* install HAProxy (using `apt-get`) along with a few other packages."),
                string.Format(
                    "* add to the system the following systemd units: `{0}`, `{1}`",
                    Constants.SystemdUnits.Haproxy + ".service",
                    Constants.SystemdUnits.SyncCerts + ".timer"),
                string.Empty,
                "HAProxy, and the periodic synchronization will not be running after installation, but will run on the next boot,",
                "they can also be started using `systemctl start <unit-name>`.",
                "The reason for this, is that configuration is required, so this units will crash and will not run anyway.",
                "See the [configuration section](#configuration) section for more info.",
                string.Empty);
            Print(indent: 1, "Certificates Synchronization");
            Print(
                indent: 2,
                "SSL certificates for domains to serve, are expected to be stored in a CIFS/SMB share, and in pkcs12 (.pfx/.p12) files.",
                string.Empty,
                "Filenames don't matter, all files will be attempted, directories are ignored.",
                "Valid files are pkcs12 files, that contain a certificate + it's private key.",
                string.Empty,
                string.Format(
                "On a random interval between {0}-{1} minutes systemd will run the `sync-certs` command,",
                Constants.SystemdUnits.SyncCertsTimer,
                Constants.SystemdUnits.SyncCertsTimer + Constants.SystemdUnits.SyncCertsTimerRandom),
                "the randomness spreads the load, so when there are multiple instances, they will not overwhelm the share.",
                string.Empty,
                "Running the command will:",
                "* mount the share (in case it was disconnected since the last attempt)",
                "* rsync the all the files in the share into a local folder (to prevent processing failing mid-run due to share disconnecting)",
                "* parse all the files, and convert them to a format that HAProxy accepts (single PEM file, key + cert + intermediates certs chain)",
                "* rsync the converted files into HAProxy's SSL directory",
                "* reload HAProxy service (this should not affect existing connections, thus zero downtime is expected).",
                string.Empty,
                "The sync process will attempt to skip invalid files in the share,",
                "this way if junk is written to the share the system will not fail completely.",
                string.Format("On the other hand, it means it's important to monitor the logs of `{0}`,", Constants.SystemdUnits.SyncCerts),
                "because some failures are tolerated, the process may exit with code 0,",
                "while in reality the synchronization is broken for whatever reason,",
                "and HAProxy is running but unable to serve SSL traffic for some/all domains.",
                string.Empty,
                string.Empty);
        }

        private static void PrintConfiguration()
        {
            Print(0, "Configuration");
            Print(
                indent: 1,
                "The system will not run without some required configuration, as some options have no sensible default value.",
                "Commands will crash when trying to call Options.Get().",
                string.Empty,
                string.Format("During install, a default configuration file is created @ '{0}',", Constants.Paths.Files.OptionsJson),
                "the file contains all known options, with their default values.",
                "Edit this file, and populate the required fields.",
                string.Empty,
                "In addition, environment variables can be passed, which will replace/override the JSON file.",
                string.Empty,
                string.Empty,
                "Below are all known configuration options:");

            var docs = new DocXmlReader(new[] { typeof(Program).Assembly });
            var defaults = new Options();
            var envSource = new OptionsSources.Env(Options.EnvPrefix);
            var map =
                (from prop in OptionsLoader<Options>.Props
                 select new
                 {
                     defaultValue = prop.GetValue(defaults),
                     description = docs.GetMemberComment(prop),
                     envName = envSource.NameToKey(prop.Name),
                     jsonName = OptionsSources.JsonData.NormalizeName(prop.Name),
                     name = prop.Name,
                 }).ToArray();

            var descriptionTable = new List<string[]>() { new[] { "Name", "Required", "Description" } };
            descriptionTable.AddRange(
                from opt in map
                select new[]
                {
                    opt.name,
                    opt.defaultValue == null ? "yes" : string.Empty,
                    Regex.Replace(opt.description, "^Gets or sets\\s+", string.Empty),
                });
            var namesTable = new List<string[]>() { new[] { "Name", "Default", "Json Name", "Environment Name" } };
            namesTable.AddRange(
                from opt in map
                select new[]
                {
                    opt.name,
                    JsonSerializer.Serialize(opt.defaultValue),
                    opt.jsonName,
                    opt.envName,
                });

            Print(
                indent: 2,
                string.Empty,
                FormatTable(descriptionTable),
                FormatTable(namesTable));
        }

        private static string FormatTable(List<string[]> tableRows)
        {
            var columnWidths = tableRows.Aggregate(
                    new int[tableRows[0].Length],
                    (cWidth, r) =>
                    {
                        var result = new int[cWidth.Length];
                        for (var idx = 0; idx < result.Length; idx++)
                        {
                            result[idx] = Math.Max(cWidth[idx], r[idx].Length);
                        }

                        return result;
                    });

            var output = new StringBuilder();
            foreach (var row in tableRows)
            {
                var line = string.Empty;
                for (var columnIdx = 0; columnIdx < row.Length; columnIdx++)
                {
                    var colStr = row[columnIdx].PadRight(columnWidths[columnIdx]);
                    if (!string.IsNullOrEmpty(line))
                    {
                        line += "\t";
                    }

                    line += colStr;
                }

                output.AppendLine(line);
            }

            return output.ToString();
        }

        private static void Print(int indent = 0, params string[] strings)
        {
            var prefix = "    ";
            for (var i = 0; i < indent; i++)
            {
                prefix += "  ";
            }

            foreach (var s in strings)
            {
                foreach (var line in s.Split("\n"))
                {
                    Console.Out.WriteLine(prefix + line);
                }
            }
        }
    }
}