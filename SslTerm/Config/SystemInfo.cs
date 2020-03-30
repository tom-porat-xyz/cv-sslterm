namespace SslTerm.Config
{
    internal class SystemInfo
    {
        private static System.Reflection.AssemblyName program = typeof(Program).Assembly.GetName();

        // Program (this executable) real name/linux name/command path
        public static readonly string ProgramFileName = string.Format(
                "{0}-{1}",
                program.Name,
                program.Version
        );
        public static readonly string ProgramName = program.Name.ToLower();
        public static readonly string ProgramBinPath = "/usr/local/bin/" + ProgramName;

        // Systemd Unit names
        public static readonly string UnitHaproxy = "haproxy";
        public static readonly string UnitSyncCerts = string.Format("{0}-sync-certs", ProgramName);
        public static readonly string UnitPrepareHaproxy = string.Format("{0}-prepare-haproxy", ProgramName);

        // Directories
        // level 1
        public static readonly string DirMountCifs = "/mnt/certs-share";
        public static readonly string DirRoot = "/opt/" + ProgramName;
        // level 2
        public static readonly string DirBin = DirRoot + "/bin";
        public static readonly string DirHaproxyFiles = DirRoot + "/data-haproxy";
        public static readonly string DirServices = DirRoot + "/services";
        public static readonly string DirSyncCerts = DirRoot + "/data-sync-certs";
        // level 3
        public static readonly string DirHaproxyCerts = DirHaproxyFiles + "/certs";
        public static readonly string DirSyncCertsCopy = DirSyncCerts + "/certs-share-copy";
        public static readonly string DirSyncCertsGen = DirSyncCerts + "/certs-gen";

        // Files
        public static readonly string FileCifsCreds = DirSyncCerts + "/cifs-credentials";
        public static readonly string FileEnvInfoHardcoded = DirRoot + "/hardcoded.json";
        public static readonly string FileHaproxyConf = DirHaproxyFiles + "/haproxy.cfg";
        public static readonly string FileHaproxyDefaultCert = DirHaproxyFiles + "/default-ssl.pem";
        public static readonly string FileHaproxyDhParam = DirHaproxyFiles + "/dhparam.pem";
    }
}