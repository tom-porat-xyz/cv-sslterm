

/*
*/
namespace SslTerm
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using Medallion.Shell;

    internal static class Linux
    {
        [DllImport("libc")]
        private static extern uint geteuid();

        [DllImport("libc")]
        private static extern int readlink(string path, byte[] buffer, int buflen);

        public static void EnsureIsRoot()
        {
            var euid = geteuid();
            var isRoot = euid == 0;
            if (!isRoot)
            {
                Program.LOGGER.Error("not running as root (euid: {euid})", euid);
                throw new Exception("must be root!!");
            }
        }

        public static string GetArgv0()
        {
            // with a self-contained exe, it's hard to get the unmodified `argv[0]`
            // see: https://github.com/dotnet/runtime/issues/13051
            // the workaround in the issue, would not work,
            // Process.GetCurrentProcess().MainModule is null...
            //
            // instead use a linux only way of finding the original command
            string p = "/proc/self/exe";
            byte[] buf = new byte[1024];
            int ret = readlink(p, buf, buf.Length);
            if (ret == -1)
            {
                throw new Exception(
                    string.Format("failed to get exe path for self (ret={})", ret)
                );
            }
            char[] cbuf = new char[ret];
            int charCount = System.Text.Encoding.Default.GetChars(buf, 0, cbuf.Length, cbuf, 0);
            return new string(cbuf, 0, charCount);
        }

        public static int Run(params string[] cmdline)
        {
            return Run(cmdline: cmdline, shell: false, exitCodes: new List<int>() { 0 });
        }

        public static int Run(string[] cmdline, bool shell = false, List<int> exitCodes = null, TextWriter stdout = null, TextWriter stderr = null)
        {
            string prog;
            string[] args;
            if (shell)
            {
                prog = "/bin/sh";
                args = new[] { "-c", string.Join(" ", cmdline) };
            }
            else
            {
                prog = cmdline[0];
                args = new string[cmdline.Length - 1];
                Array.Copy(cmdline, 1, args, 0, args.Length);
            }

            Program.LOGGER.Debug("running shell command: [{cmd}]", cmdline);

            stdout = stdout ?? new RunLogger(NLog.LogLevel.Trace);
            stderr = stderr ?? new RunLogger(NLog.LogLevel.Trace);

            var cmdObj = Command.Run(prog, args);
            var waitStdout = cmdObj.StandardOutput.PipeToAsync(stdout, leaveWriterOpen: true);
            var waitStdErr = cmdObj.StandardError.PipeToAsync(stderr, leaveWriterOpen: true);

            var result = cmdObj.Result;
            waitStdout.Wait();
            waitStdErr.Wait();

            stdout.Close();
            stderr.Close();

            var code = result.ExitCode;
            if (exitCodes == null || exitCodes.Contains(code))
            {
                return result.ExitCode;
            }
            Program.LOGGER.Fatal("command [{cmd}] failed, exit code: {exitCode}", cmdline, code);
            throw new Exception(string.Format("command failed: {0}", cmdline));
        }

        private class RunLogger : System.IO.TextWriter
        {
            private char[] buffer;
            private int idx;
            private NLog.LogLevel loglevel;

            public RunLogger(NLog.LogLevel loglevel)
            {
                this.buffer = new char[8096];
                this.idx = 0;
                this.loglevel = loglevel;
            }

            public override Encoding Encoding
            {
                get { return Encoding.UTF8; }
            }

            public override void Write(char c)
            {
                if (c.Equals('\n'))
                {
                    Program.LOGGER.Log(this.loglevel, "\t" + new string(this.buffer));
                    Array.Clear(this.buffer, 0, this.idx);
                    this.idx = 0;
                }
                else
                {
                    this.buffer[this.idx++] = c;
                }
            }
        }
    }
}