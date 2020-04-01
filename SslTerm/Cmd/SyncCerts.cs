namespace SslTerm.Cmd
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Org.BouncyCastle.Asn1.X509;
    using Org.BouncyCastle.OpenSsl;
    using Org.BouncyCastle.Pkcs;
    using SslTerm.Config;

    public static class SyncCerts
    {
        public static void DoSyncCerts()
        {
            Linux.EnsureIsRoot();
            EnvInfo.Load();

            MountShare();
            CopyShareContents();
            GenerateLocalCerts();
            UpdateHaproxy();
        }

        private static void MountShare()
        {
            var mountPoint = SystemInfo.DirMountCifs;
            var credsFile = SystemInfo.FileCifsCreds;

            Linux.Run("install", "-m", "400", "/dev/null", credsFile);
            File.WriteAllText(credsFile, Templates.RenderTemplate("cifs-credentials"));

            // normalize the UNC path for the mount to '//<mount>[/<paths>]'
            var cifsUrl = EnvInfo.Get().CifsUrl;
            cifsUrl = "//" + cifsUrl.TrimStart('/').TrimStart('\\');
            cifsUrl = cifsUrl.Replace('\\', '/');

            var smbVersion = EnvInfo.Get().CifsVersion;

            var mountOptions = new List<string>()
            {
                "credentials=" + credsFile,
                "ro",
                "vers=" + smbVersion,
                "file_mode=0400",
                "dir_mode=0500",
                "nounix",
            };

            Linux.Run(
                cmdline: new[] { "umount", "-l", SystemInfo.DirMountCifs },
                exitCodes: new List<int>() { 0, 32 });

            Linux.Run(
                "mount.cifs",
                "-o",
                string.Join(",", mountOptions),
                cifsUrl,
                SystemInfo.DirMountCifs);
        }

        private static void CopyShareContents()
        {
            Linux.Run(
                "rsync",
                "--archive",
                "--delete",
                SystemInfo.DirMountCifs + "/",
                SystemInfo.DirSyncCertsCopy);
        }

        private static void GenerateLocalCerts()
        {
            Program.LOGGER.Info("generating certificates");

            // clean target directory - so removal from the share will take effect.
            // certs that are still valid will be re-created.
            Linux.Run("find", SystemInfo.DirSyncCertsGen, "-type", "f", "-delete");

            // dirs are not supported, but if they exists,
            // log about it so it will be known without needing to check this source code.
            var dirs = Directory.EnumerateDirectories(SystemInfo.DirSyncCertsCopy);
            foreach (var d in dirs)
            {
                Program.LOGGER.Debug("ignoring directory (recursive processing not supported): '{dir}'", d);
            }

            // read all the files in the local copy of the share,
            // in the end it will spit out normalized key+cert files, if the cert is valid.
            var files = Directory.EnumerateFiles(SystemInfo.DirSyncCertsCopy);
            foreach (var f in files)
            {
                try // FIXME - this needs to be handled inside ProcessCertificate()
                {
                    ProcessCertificate(f, SystemInfo.DirSyncCertsGen);
                }
                catch (Exception e)
                {
                    Program.LOGGER.Debug("file {} crashed ProcessCertificate(): {}", f, e);
                }

            }

            var validCount = Directory.EnumerateFiles(SystemInfo.DirSyncCertsGen).Count();
            Program.LOGGER.Info("finished generating certificates, #sharefiles: {} #validcerts: {}", files.Count(), validCount);
        }

        private static void UpdateHaproxy()
        {
            Linux.Run("rsync", "-a", "--delete", SystemInfo.DirSyncCertsGen + "/", SystemInfo.DirHaproxyCerts);
            Linux.Run("systemctl", "reload", SystemInfo.UnitHaproxy);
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
                    var alias = (string) iterator.Current;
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