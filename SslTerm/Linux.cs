namespace SslTerm
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using Medallion.Shell;

    /// <summary>
    /// Contains helpers for doing Linux specific actions.
    /// </summary>
    public static class Linux
    {
        /// <summary>
        /// Check if the current user is root.
        ///
        /// Performing this check before trying to do something that requires root,
        /// will crash the program with an explicit message,
        /// VS debugging shell command permissions errors and figuring out it didnt work because you are not root.
        /// </summary>
        public static class RootCheck
        {
            /// <summary>
            /// Throws an exception if the program is not run by root (or sudo).
            /// </summary>
            /// <exception cref="InvalidOperationException">when user is not root.</exception>
            public static void ThrowIfNotRoot()
            {
                var euid = geteuid();
                var isRoot = euid == 0;
                if (!isRoot)
                {
                    Program.LOGGER.Error("not running as root (euid: {euid})", euid);
                    throw new InvalidOperationException("must be root!!");
                }
            }

#pragma warning disable SA1300 // ignore the name of the function, it is external!
            [DllImport("libc")]
            private static extern uint geteuid();
#pragma warning restore SA1300
        }

        /// <summary>
        /// Find argv0, i.e the path to executable of this process.
        ///
        /// For example when running `ls` argv0 can be `/usr/bin/ls` or `/bin/ls` depending on the distro.
        /// In our case, we want to know where our executable is located.
        /// </summary>
        public static class Argv0
        {
            /// <summary>
            /// Gets the local path of this program.
            /// </summary>
            /// <returns>full path to this program.</returns>
            /// <exception cref="NotSupportedException">if failed for any reason.</exception>
            public static string Get()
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
                    throw new NotSupportedException(
                        string.Format("failed to get exe path for self (ret={})", ret));
                }

                char[] cbuf = new char[ret];
                int charCount = System.Text.Encoding.Default.GetChars(buf, 0, cbuf.Length, cbuf, 0);
                return new string(cbuf, 0, charCount);
            }

#pragma warning disable SA1300 // ignore the name of the function, it is external!
            [DllImport("libc")]
            private static extern int readlink(string path, byte[] buffer, int buflen);
#pragma warning restore SA1300
        }

        /// <summary>
        /// Run other programs as a subprocess.
        /// </summary>
        public class Run
        {
            /// <summary>
            /// Gets or sets the command to execute.
            ///
            /// To run a command with a shell (to support redirect and pipes),
            /// the value should be something like <c>new[] { "/bin/sh",  "-c", "echo CountFiles=$(ls -1 / | wc -l)" }</c>.
            ///
            /// For regular cases, the command is the first item in the array,
            /// Each argument is it's own item.
            /// An example: <c>new [] { "ls", "-l", "-h", "/tmp/" }</c>.
            /// </summary>
            public string[] Cmdline { get; set; }

            /// <summary>
            /// Gets or sets a value indicating whether to emit a log line,
            /// containing the entire command line, before running it.
            /// </summary>
            public bool LogCmdline { get; set; } = true;

            /// <summary>
            /// Gets or sets a list of accepted exit codes.
            ///
            /// This allows to specify a list of known exit codes, that dont need to throw an exception.
            ///
            /// Setting it to null or an empty list, will make all codes accepted (no error checking).
            /// </summary>
            public List<int> ExitCodes { get; set; } = new List<int>() { 0 };

            /// <summary>
            /// Gets or sets a writer for the subprocess stdout stream.
            ///
            /// Could be set to redirect/captrue the output.
            /// </summary>
            public TextWriter Stdout { get; set; } = new ShellLogger(NLog.LogLevel.Debug);

            /// <summary>
            /// Gets or sets a writer for the subprocess stderr stream.
            ///
            /// Could be set to redirect/captrue the output.
            /// </summary>
            public TextWriter Stderr { get; set; } = new ShellLogger(NLog.LogLevel.Debug);

            /// <summary>
            /// Simple way to run a linux command.
            ///
            /// * before the command is a executed, a log line will be emitted.
            /// * stdout/stderr will be logged to console.
            /// * if the command exits with a non-zero code raise exception.
            ///
            /// To override any of this behaviours - use <see cref="Execute(Action{Run})"/>.
            /// </summary>
            /// <param name="cmdline">command to run, as array. See <see cref="Cmdline"/>.</param>
            /// <exception cref="Exception">for unknown exit codes or other errors.</exception>
            public static void Execute(params string[] cmdline)
            {
                new Run() { Cmdline = cmdline }.Execute();
            }

            /// <summary>
            /// Flexible way to run a linux command. Use it to override default behaviour.
            /// </summary>
            /// <param name="setOptions">function to directly set all of the <see cref="Run"/> properties.</param>
            /// <returns>exit code for the command (if it specified as a know exit code).</returns>
            /// <exception cref="Exception">for unknown exit codes or other errors.</exception>
            public static int Execute(Action<Run> setOptions)
            {
                var run = new Run();
                setOptions(run);
                return run.Execute();
            }

            private static CommandResult Subprocess(string[] cmdline, TextWriter stdout, TextWriter stderr)
            {
                if (cmdline == null || cmdline.Length == 0)
                {
                    throw new ArgumentException("'cmdline' must contain at least 1 item - no command to run");
                }

                /* prepare the commandline, break the list into `head:tail[]` */
                var prog = cmdline[0];
                var args = new string[cmdline.Length - 1];
                Array.Copy(cmdline, 1, args, 0, args.Length);

                /* utilize Medallion.Shell to do the heavy lifting of process management.

                    after initializing the command,
                    disable stdin - to try and prevent interactive programs from hanging on input
                    redirect stdout & stderr if needed.
                    accessing the `Command.Result` property will wait until the subprocess finished running.
                */
                var subprocess = Command.Run(prog, args);
                subprocess.RedirectFrom(File.OpenRead("/dev/null"));
                if (stdout != null)
                {
                    subprocess = subprocess.RedirectTo(stdout);
                }

                if (stderr != null)
                {
                    subprocess = subprocess.RedirectStandardErrorTo(stderr);
                }

                return subprocess.Result;
            }

            private int Execute()
            {
                var cmdline = this.Cmdline;
                if (this.LogCmdline)
                {
                    Program.LOGGER.Debug("running shell command: [{cmd}]", cmdline);
                }

                var result = Subprocess(cmdline, this.Stdout, this.Stderr);

                this.Stdout.Flush();
                this.Stderr.Flush();

                var code = result.ExitCode;
                if (this.ExitCodes == null || this.ExitCodes.Count == 0 || this.ExitCodes.Contains(code))
                {
                    return result.ExitCode;
                }

                Program.LOGGER.Fatal("command [{cmd}] failed, exit code: {exitCode}", cmdline, code);
                throw new Exception(string.Format("command failed: {0}", cmdline));
            }

            /// <summary>
            /// Writer that prints lines to the global logger.
            ///
            /// Lines will be written intended by a tab.
            /// </summary>
            private class ShellLogger : System.IO.TextWriter
            {
                private char[] buffer;
                private int idx;
                private NLog.LogLevel loglevel;

                public ShellLogger(NLog.LogLevel loglevel)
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
                        this.Flush();
                        return;
                    }

                    if (this.idx == this.buffer.Length)
                    {
                        this.Flush();
                    }

                    this.buffer[this.idx++] = c;
                }

                public override void Flush()
                {
                    if (this.idx == 0)
                    {
                        return;
                    }

                    var line = "\t" + new string(this.buffer, 0, this.idx);

                    Program.LOGGER.Log(this.loglevel, line);

                    Array.Clear(this.buffer, 0, this.idx);
                    this.idx = 0;
                }
            }
        }
    }
}
