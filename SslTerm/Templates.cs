
/*
*/
namespace SslTerm
{
    using System;
    using System.IO;
    using Microsoft.Extensions.FileProviders;
    using SmartFormat;
    using SslTerm.Config;

    internal static class Templates
    {
        private static readonly EmbeddedFileProvider Files = new EmbeddedFileProvider(typeof(Program).Assembly, "SslTerm.templates");

        public static string RenderTemplate(string name)
        {
            var templateFile = Files.GetFileInfo(name);
            if (!templateFile.Exists)
            {
                throw new Exception(string.Format("template not found: '{0}'", name));
            }

            var template = new StreamReader(templateFile.CreateReadStream()).ReadToEnd();

            var variablesData = new
            {
                SystemInfo = new SystemInfo(),
                EnvInfo = Options.Get(noInit: true),
            };

            var rendered = Smart.Format(template, variablesData);
            return rendered;
        }
    }
}