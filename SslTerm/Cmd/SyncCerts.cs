namespace SslTerm.Cmd
{
    using System;
    using System.Collections.Generic;
    using System.CommandLine;
    using System.CommandLine.Invocation;
    using System.IO;
    using System.Linq;
    using SslTerm.Config;
    using SslTerm.Util;

    /// <summary>
    /// SyncCerts command.
    ///
    /// This command should run on the host on a regular interval,
    /// it will:
    /// * Mount a CIFS share that is expected to hold certificates.
    /// * Copy the share contents to a local directory.
    /// * Parse all the certificate files and convert them to a single PEM file.
    /// * Copy certs to HAProxy's certificates folder.
    /// * Reload HAProxy so it will pick up changes.
    ///
    /// HAProxy requires each domain to be a single PEM file, with the key and cert chain concatenated.
    ///
    /// HAProxy will not ignore invalid files, instead it will crash,
    /// to counter this, when the sync process finds invalid input, it will log it and continue.
    ///
    /// Sync supports PKCS12 certificates ('.p12'/'.pfx' files),
    /// with a single RSA key,
    /// a certificate signed by this key (this is the domain to serve),
    /// any intermediate certificates.
    ///
    /// Input is matched based on the file contents!! Doesn't matter what the file name/extension is.
    /// </summary>
    public static class SyncCerts
    {
        /// <summary>
        /// Gets the CLI library object for running this command.
        /// </summary>
        public static Command Cmd
        {
            get
            {
                var cmd = new Command("sync-certs");
                cmd.AddOption(new Option<bool>("--no-mount", "skip cifs mount"));
                cmd.Description = "Copy certificates from the share, feed them to HAProxy";
                cmd.Handler = CommandHandler.Create<bool>(RunCommand);
                return cmd;
            }
        }

        /// <summary>
        /// Run this command.
        /// </summary>
        /// <param name="noMount">skip calling `mount.cifs` command.</param>
        public static void RunCommand(bool noMount = false)
        {
            Linux.RootCheck.ThrowIfNotRoot();
            Options.Get();

            if (!noMount)
            {
                MountShare();
            }

            CopyShareContents();
            GenerateLocalCerts();
            UpdateHaproxy();
        }

        private static void MountShare()
        {
            var mountPoint = Constants.Paths.Folders.MountPoint;
            var credsFile = Constants.Paths.Files.SyncCertsCifsCreds;

            File.WriteAllText(
                credsFile.Path,
                Templates.RenderTemplate("cifs-credentials"));
            credsFile.FixPermissions();

            // normalize the UNC path for the mount to '//<mount>[/<paths>]'
            var cifsUrl = Options.Get().CifsUrl;
            cifsUrl = "//" + cifsUrl.TrimStart('/').TrimStart('\\');
            cifsUrl = cifsUrl.Replace('\\', '/');

            var smbVersion = Options.Get().CifsVersion;

            var mountOptions = new List<string>()
            {
                "credentials=" + credsFile,
                "ro",
                "vers=" + smbVersion,
                "file_mode=0400",
                "dir_mode=0500",
                "nounix",
            };

            Linux.Run.Execute(
                (run) =>
                {
                    run.ExitCodes = new List<int>() { 0, 32 };
                    run.Cmdline = new[] { "umount", "-l", mountPoint.Path };
                });

            Linux.Run.Execute(
                "mount.cifs",
                "-o",
                string.Join(",", mountOptions),
                cifsUrl,
                mountPoint.Path);
        }

        private static void CopyShareContents()
        {
            Linux.Run.Execute(
                "rsync",
                "--archive",
                "--chown=root:sudo",
                "--chmod=D750,F600",
                "--delete",
                Constants.Paths.Folders.MountPoint + "/",
                Constants.Paths.Folders.SyncCertsDataLocal.Path);
        }

        private static void UpdateHaproxy()
        {
            Linux.Run.Execute(
                "rsync",
                "--archive",
                "--chown=root:sudo",
                "--chmod=D750,F600",
                "--delete",
                Constants.Paths.Folders.SyncCertsDataGen.Path + "/",
                Constants.Paths.Folders.HaproxyDataCerts.Path);
            Linux.Run.Execute("systemctl", "reload", Constants.SystemdUnits.Haproxy);
        }

        private static void GenerateLocalCerts()
        {
            Program.LOGGER.Info("generating certificates");
            var sourceFolder = Constants.Paths.Folders.SyncCertsDataLocal.Path;
            var destFolder = Constants.Paths.Folders.SyncCertsDataGen.Path;

            /* clean target directory - so removal from the share will take effect.
                we are re-processing all the certificates anyways...
             */
            Linux.Run.Execute("find", destFolder, "-type", "f", "-delete");

            var dirs = Directory.EnumerateDirectories(sourceFolder);
            var files = Directory.EnumerateFiles(sourceFolder);
            foreach (var d in dirs)
            {
                /* dirs are not supported, but if they exists,
                   log about it so it will be known without needing to check this source code.
                */
                Program.LOGGER.Debug("ignoring directory (recursive processing not supported): '{dir}'", d);
            }

            Program.LOGGER.Debug("start processing {} files from {}", files.Count(), sourceFolder);
            var okCount = 0;
            var failCount = 0;
            foreach (var f in files)
            {
                var ok = ProcessCertificate(f, destFolder);
                if (ok)
                {
                    okCount += 1;
                }
                else
                {
                    failCount += 1;
                }
            }

            Program.LOGGER.Info("finished generating certificates, #sharefiles: {} #ok: {} #error: {}", files.Count(), okCount, failCount);
        }

        private static bool ProcessCertificate(string filename, string dstDir)
        {
            Certificates.Bundle bundle;
            string commonName;
            string pemOutput;

            var fileContent = File.ReadAllBytes(filename);
            try
            {
                bundle = Certificates.Bundle.Parse(fileContent);
                commonName = bundle.GetCommonName();
                pemOutput = bundle.AsPem();
            }
            catch (Certificates.Invalid e)
            {
                Program.LOGGER.Debug("failed to load pkcs12 from: {filename} ({err})", Path.GetFileName(filename), e.Message);
                return false;
            }
            catch (Exception e)
            {
                Program.LOGGER.Error("file {filename} crashed ProcessCertificate(): {e}", filename, e);
                return false;
            }

            Program.LOGGER.Debug("good conversion of pkcs12 to pem: {filename} ({domain})", Path.GetFileName(filename), commonName);

            var outFilename = Path.GetFullPath(dstDir + "/" + commonName + ".pem");
            using (var outFile = new StreamWriter(outFilename))
            {
                Linux.Run.Execute((opts) =>
                    {
                        opts.LogCmdline = false;
                        opts.Cmdline = new[] { "chmod", "600", outFilename };
                    });
                outFile.Write(pemOutput);
            }

            return true;
        }
    }
}
