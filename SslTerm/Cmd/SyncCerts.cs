namespace SslTerm.Cmd
{
    using System;
    using System.Collections.Generic;
    using System.CommandLine;
    using System.CommandLine.Invocation;
    using System.IO;
    using System.Linq;
    using Org.BouncyCastle.Asn1.X509;
    using Org.BouncyCastle.OpenSsl;
    using Org.BouncyCastle.Pkcs;
    using SslTerm.Config;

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
                "--delete",
                Constants.Paths.Folders.MountPoint + "/",
                Constants.Paths.Folders.SyncCertsDataLocal.Path);
        }

        private static void GenerateLocalCerts()
        {
            Program.LOGGER.Info("generating certificates");

            // clean target directory - so removal from the share will take effect.
            // certs that are still valid will be re-created.
            Linux.Run.Execute("find", Constants.Paths.Folders.SyncCertsDataGen.Path, "-type", "f", "-delete");

            // dirs are not supported, but if they exists,
            // log about it so it will be known without needing to check this source code.
            var dirs = Directory.EnumerateDirectories(Constants.Paths.Folders.SyncCertsDataLocal.Path);
            foreach (var d in dirs)
            {
                Program.LOGGER.Debug("ignoring directory (recursive processing not supported): '{dir}'", d);
            }

            // read all the files in the local copy of the share,
            // in the end it will spit out normalized key+cert files, if the cert is valid.
            var files = Directory.EnumerateFiles(Constants.Paths.Folders.SyncCertsDataLocal.Path);
            foreach (var f in files)
            {
                // FIXME - this needs to be handled inside ProcessCertificate()
                try
                {
                    ProcessCertificate(f, Constants.Paths.Folders.SyncCertsDataGen.Path);
                }
                catch (Exception e)
                {
                    Program.LOGGER.Debug("file {} crashed ProcessCertificate(): {}", f, e);
                }
            }

            var validCount = Directory.EnumerateFiles(Constants.Paths.Folders.SyncCertsDataGen.Path).Count();
            Program.LOGGER.Info("finished generating certificates, #sharefiles: {} #validcerts: {}", files.Count(), validCount);
        }

        private static void UpdateHaproxy()
        {
            Linux.Run.Execute("rsync", "-a", "--delete", Constants.Paths.Folders.SyncCertsDataGen.Path + "/", Constants.Paths.Folders.HaproxyDataCerts.Path);
            Linux.Run.Execute("systemctl", "reload", Constants.SystemdUnits.Haproxy);
        }

        private static void ProcessCertificate(string filename, string dstDir)
        {
            var store = new Pkcs12Store();
            string id;
            try
            {
                // protect `Pkcs12Store.Load()` from empty input,
                // otherwise an empty file ('/dev/null' for example) will crash it with NullReferenceException
                var fileBytes = File.ReadAllBytes(filename);
                if (fileBytes.Length == 0)
                {
                    throw new IOException("file is empty");
                }

                var emptyPass = new char[0];
                var fileStream = new MemoryStream(fileBytes);
                store.Load(fileStream, emptyPass); // may throw IOException for invalid files

                // after loading inspect the store contents
                //
                // messy code, because it the store object returns a non generic IEnumerable.
                // also,
                // there may be multiple keys & certificates,
                // we expect to find only 1 valid key.
                var storeKeys = new List<string>();

                var iterator = store.Aliases.GetEnumerator();
                while (iterator.MoveNext())
                {
                    var alias = (string)iterator.Current;
                    var keyForAlias = store.GetKey(alias);
                    if (keyForAlias == null)
                    {
                        continue;
                    }

                    storeKeys.Add(alias);
                }

                if (storeKeys.Count != 1)
                {
                    throw new IOException(string.Format("{0} out of {1} entries in the Pkcs12Store have a key associated, it should contain exactly 1 key", storeKeys.Count, store.Count));
                }

                id = storeKeys[0];
            }
            catch (IOException e)
            {
                Program.LOGGER.Debug("failed to load pkcs12 from: {filename} ({err})", Path.GetFileName(filename), e.Message);
                return;
            }

            var chain = store.GetCertificateChain(id);
            var serverCert = store.GetCertificate(id).Certificate;
            var privateKey = store.GetKey(id).Key;

            var commonName = serverCert.SubjectDN.GetValueList(X509Name.CN)[0];

            using (var outFile = new StreamWriter(dstDir + "/" + commonName + ".pem"))
            {
                var pemWriter = new PemWriter(outFile);
                foreach (var chainCert in chain)
                {
                    pemWriter.WriteObject(chainCert.Certificate);
                }

                pemWriter.WriteObject(privateKey);
            }

            Program.LOGGER.Debug("good conversion of pkcs12 to pem: {filename} ({domain})", Path.GetFileName(filename), commonName);
        }
    }
}
