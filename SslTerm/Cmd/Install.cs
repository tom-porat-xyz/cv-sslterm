namespace SslTerm.Cmd
{
    using System.IO;
    using SslTerm.Config;

    public static class Install
    {
        public static void DoInstall()
        {
            Linux.EnsureIsRoot();
            MakeDirs();
            SetupBin();
            SetupServices();
            InstallPackages();
        }

        private static void MakeDirs()
        {
            var dirs = new[]
            {
                SystemInfo.DirMountCifs,
                SystemInfo.DirRoot,

                SystemInfo.DirBin,
                SystemInfo.DirHaproxyFiles,
                SystemInfo.DirServices,
                SystemInfo.DirSyncCerts,

                SystemInfo.DirHaproxyCerts,
                SystemInfo.DirSyncCertsCopy,
                SystemInfo.DirSyncCertsGen,

            };
            foreach (var d in dirs)
            {
                Linux.Run("install", "-d", d);
            }
        }

        private static void SetupBin()
        {
            var copyFrom = Linux.GetArgv0();
            var copyTo = string.Format("{0}/{1}", SystemInfo.DirBin, SystemInfo.ProgramFileName);
            Linux.Run("install", "-m", "755", copyFrom, copyTo);
            Linux.Run("ln", "-f", "-s", copyTo, SystemInfo.ProgramBinPath);
        }

        private static void SetupServices()
        {
            var unitFiles = new[]
            {
                new
                {
                    name = SystemInfo.UnitPrepareHaproxy + ".service",
                    contents = Templates.RenderTemplate("prepare-haproxy.service"),
                },
                new
                {
                    name = SystemInfo.UnitSyncCerts + ".service",
                    contents = Templates.RenderTemplate("sync-certs.service"),
                },
                new
                {
                    name = SystemInfo.UnitSyncCerts + ".timer",
                    contents = Templates.RenderTemplate("sync-certs.timer"),
                },
            };
            foreach (var unit in unitFiles)
            {
                string filename = SystemInfo.DirServices + "/" + unit.name;
                File.WriteAllText(filename, unit.contents);
                Linux.Run("systemctl", "link", filename);
            }

            Linux.Run("systemctl", "daemon-reload");
            Linux.Run("systemctl", "enable", SystemInfo.UnitPrepareHaproxy);
            Linux.Run("systemctl", "enable", SystemInfo.UnitSyncCerts + ".timer");
        }

        private static void InstallPackages()
        {
            Linux.Run("systemctl", "mask", SystemInfo.UnitHaproxy);
            Linux.Run("apt-get", "update", "-q");
            Linux.Run("apt-get", "install", "-y", "-q", "--no-install-recommends",
                      "cifs-utils",
                      "haproxy",
                      "haproxy-doc",
                      "openssl");
            Linux.Run("systemctl", "unmask", SystemInfo.UnitHaproxy);
            Linux.Run("systemctl", "enable", SystemInfo.UnitHaproxy);
        }
    }
}




/*


    HardcodedCfgFile = {RootDir}/hardcoded.cfg



    System    -------------
    ProgramFilename = "TODO: name & version from assembly"
    ProgramName = "TODO: lower-name from assembly"
    ProgramBinPath = "/usr/local/bin/${ProgramName}"

    // Systemd unit names
    UnitHaproxy = "haproxy"
    UnitSyncCerts = "${ProgramName}-sync-certs"
    UnitPrepareHaproxy = "${ProgramName}-prepare-haproxy"

    // Directories
    DirRoot = /opt/${ProgramName}
    DirBin = ${DirRoot}/bin
    DirServices = ${DirRoot}/services
    DirHaproxyFiles = ${DirRoot}/data-haproxy
    DirSyncCerts = ${DirRoot}/data-sync-certs


        ------------------------------------------------
    CertsShareCifsUrl       # required
    CertsShareCifsDomain    # optional (default="")
    CertsShareCifsUsername  # optional (default="")
    CertsShareCifsPassword  # optional (default="")

    BackendUrls   # required (list of urls)






        /opt/sslterm/
                |______ bin/                        # symlink the latest binary to /usr/local/bin/sslterm
                |        |____SslTerm-1.0.0
                |______ services/                   # systemd link so this services will be enabled
                |        |____ sslterm-sync-certs.timer
                |        |____ sslterm-sync-certs.service
                |        |____ sslterm-prepare-haproxy.service
                |______ hardcoded.cfg               # optional baked                 |______ data-haproxy/               # runtime data - managed by `prepare-haproxy` command
                |        |____ haproxy.cfg
                |        |____ dh.params
                |        |____ default-cert.pem
                |        |____ certs/               # copy of '../data-sync-certs/certs-gen'
                |        |        |_ <domain1>.pem
                |        |        |_ <domain2>.pem
                |______ data-sync-certs/            # runtime data - managed by `sync-certs` command
                            |____ certs-mnt-copy/      # `rsync` from mountpoint to here
                            |        |_ <domain1>.pfx
                            |        |_ <domain2>.key.pem
                            |        |_ <domain2>.crt.pem
                            |____ certs-gen/           # result of processing all input in './certs-mnt-copy/'
                            |        |_ <domain1>.pem
                            |        |_ <domain2>.pem
                            |____ cifs-mnt-credentials

        `sslterm sync-certs`
                1. read `hardcoded.cfg`, environment variables, cloud-init, w/e...
                2. generate '{syncWorkdir}/cifs-mnt-credentials'
                3. run `mount.cifs //{CifsUrl} /mnt/certs-share -o ro,credentials={credsfile}`
                4. run `rsync /mnt/certs-share/ {SyncWorkdir}/certs-mnt-copy`
                5. <<Process certificates, one by one,
                            from: '{SyncWorkdir}/certs-mnt-copy'
                            to: '{SyncWorkdir}/certs-gen' >>
                6. copy the contents of {SyncWorkdir}/certs-gen to {HaproxyWorkdir}/certs/

        `sslterm prepare-haproxy`
                1. read `hardcoded.cfg`, environment variables, cloud-init, w/e...
                2. generate dh.params (or not...)
                3. generate default-cert (or not...)
                4. generate 'haproxy.cfg' from template, this will include {BackendUrls}
                5. check if '{HaproxyWorkdir}/certs/' is populated, if not block/crash (SSL Certificates are not available yet...)
                6. exit 0 (systemd will run haproxy after that)



*/
