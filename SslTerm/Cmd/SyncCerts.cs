namespace SslTerm.Cmd
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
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

            var mountOptions = new List<string>()
            {
                "credentials=" + credsFile,
                "ro",
                "vers=2.1",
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
            Linux.Run("rm", "-rf", SystemInfo.DirSyncCertsGen + "/*.pem");

            // dirs are not supported, but if they exists,
            // log about it so it will be known without needing to check this source code.
            var dirs = Directory.EnumerateDirectories(SystemInfo.DirSyncCertsCopy);
            foreach (var d in dirs)
            {
                Program.LOGGER.Debug("ignoring directory (recursive processing not supported): '{dir}'", d);
            }

            // read all the files in the local copy of the share,
            // CertsGenerator will the logic of sifting through it all,
            // in the end it will spit out normalized key+cert files, if the cert is valid.
            var gen = new CertsGenerator();
            var files = Directory.EnumerateFiles(SystemInfo.DirSyncCertsCopy);
            foreach (var f in files)
            {
                gen.Add(f);
            }

            foreach (var tup in gen.GetCerts())
            {
                var domain = tup.Item1;
                var contents = tup.Item2;
                var filename = string.Format("{0}/{1}.pem", SystemInfo.DirSyncCertsGen, domain);
                File.WriteAllText(filename, contents);
                Program.LOGGER.Debug("valid domain: {domain}", domain);
            }

            var validCount = Directory.EnumerateFiles(SystemInfo.DirSyncCertsGen).Count();
            Program.LOGGER.Info("finished generating certificates, #sharefiles: {} #validcerts: {}", files.Count(), validCount);
        }

        private static void UpdateHaproxy()
        {
            Linux.Run("rsync", "-a", "--delete", SystemInfo.DirSyncCertsGen + "/", SystemInfo.DirHaproxyCerts);
            Linux.Run("systemctl", "reload", SystemInfo.UnitHaproxy);
        }

        private class CertsGenerator
        {
            private static readonly string CertSuffix = "-full.crt";
            private static readonly string KeySuffix = "-key.key";

            private Dictionary<string, string> certsByDomain;
            private Dictionary<string, string> keysByDomain;

            public CertsGenerator()
            {
                this.certsByDomain = new Dictionary<string, string>();
                this.keysByDomain = new Dictionary<string, string>();
            }

            public void Add(string file)
            {
                Dictionary<string, string> addTo;
                if (file.EndsWith(KeySuffix))
                {
                    addTo = this.keysByDomain;
                }
                else if (file.EndsWith(CertSuffix))
                {
                    addTo = this.certsByDomain;
                }
                else
                {
                    Program.LOGGER.Debug("ignoring file (unknown filename suffix): '{file}'", file);
                    return;
                }

                var domain = Path.GetFileName(file).Replace(CertSuffix, string.Empty).Replace(KeySuffix, string.Empty);
                addTo.Add(domain, file);
            }

            public IEnumerable<Tuple<string, string>> GetCerts()
            {
                var domainList = this.certsByDomain.Keys.Union(this.keysByDomain.Keys);
                foreach (var domain in domainList)
                {
                    var hasKey = this.keysByDomain.ContainsKey(domain);
                    var hasCert = this.certsByDomain.ContainsKey(domain);
                    if (!hasKey || !hasCert)
                    {
                        Program.LOGGER.Debug("missing files for domain: '{domain}' (hasKey: {} hasCert: {})", domain, hasKey, hasCert);
                        continue;
                    }

                    var key = this.keysByDomain[domain];
                    var cert = this.certsByDomain[domain];
                    //var isValid = this.ValidateCert(cert) && this.ValidateKey(key) && this.ValidateMatch(cert, key);
                    var isValid = this.ValidateCert(cert) && this.ValidateKey(key); // FIXME the match is not working with a chain
                    if (!isValid)
                    {
                        continue;
                    }

                    var combined = File.ReadAllText(cert) + File.ReadAllText(key);
                    yield return new Tuple<string, string>(domain, combined);
                }
            }

            private bool ValidateCert(string certFile)
            {
                var msg = new StringWriter();
                var code = Linux.Run(
                                        cmdline: new[] { "openssl", "verify", certFile },
                                        stdout: msg,
                                        stderr: msg);
                var isValid = code == 0;
                if (!isValid)
                {
                    Program.LOGGER.Debug("invalid cert: '{certFile}' ('{msg}')", certFile, msg);
                }

                return isValid;
            }

            private bool ValidateKey(string keyFile)
            {
                var msg = new StringWriter();
                var code = Linux.Run(
                    cmdline: new[] { "openssl", "rsa", "-noout", "-in", keyFile },
                    stdout: msg,
                    stderr: msg);

                var isValid = code == 0;
                if (!isValid)
                {
                    Program.LOGGER.Debug("invalid key: '{keyFile}' ('{msg}')", keyFile, msg);
                }

                return isValid;
            }

            private bool ValidateMatch(string certFile, string keyFile)
            {
                var keyMod = new StringWriter();
                var certMod = new StringWriter();

                Linux.Run(cmdline: new[] { "openssl", "rsa", "-noout", "-modulus", "-in", keyFile }, exitCodes: new List<int>() { 0 }, stdout: keyMod);
                Linux.Run(cmdline: new[] { "openssl", "x509", "-noout", "-modulus", "-in", certFile }, exitCodes: new List<int>() { 0 }, stdout: certMod);

                var isValid = keyMod.ToString().Equals(certMod.ToString());
                if (!isValid)
                {
                    Program.LOGGER.Fatal("key: {}", keyMod.ToString());
                    Program.LOGGER.Fatal("crt: {}", certMod.ToString());
                    Program.LOGGER.Debug("key does not match the certificate: '{keyFile}' '{certFile}'", keyFile, certFile);
                }

                return isValid;
            }
        }
    }
}