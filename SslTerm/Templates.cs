namespace SslTerm
{
    using System;
    using System.IO;
    using System.Reflection;
    using Microsoft.Extensions.FileProviders;
    using SmartFormat;
    using SslTerm.Config;

    /// <summary>
    /// Utility class for "rendering" templates.
    /// </summary>
    internal static class Templates
    {
        /* Embedded file provider, serves files from within the assembly,
         * given that the `.csproj` file has Emedded resource directive to include the files.
         * i.e
         *   <ItemGroup><EmbeddedResource Include="templates\**" /></ItemGroup>
         */
        private static Assembly assembly = typeof(Program).Assembly;
        private static string folderName = "templates";
        private static string baseNamespace = assembly.GetName().Name + "." + folderName; // SslTerm.templates

        private static EmbeddedFileProvider files = new EmbeddedFileProvider(assembly, baseNamespace);

        /// <summary>
        /// Renders one of the embedded template files, replacing it's placerholders with runtime values.
        /// </summary>
        /// <param name="name">Name of the file in 'templates/' folder.</param>
        /// <returns>Rendered template as a string.</returns>
        /// <exception cref="ArgumentException">If no template found for this name.</exception>
        public static string RenderTemplate(string name)
        {
            var templateFile = files.GetFileInfo(name);
            if (!templateFile.Exists)
            {
                throw new ArgumentException(string.Format("template not found: '{0}'", name));
            }

            var template = new StreamReader(templateFile.CreateReadStream()).ReadToEnd();

            /* pass the configuration classes instances to the templates,
             * use the same name as the class so the placerholders will look nice.
             */
            var variablesData = new
            {
                Files = new Constants.Paths.Files(),
                Folders = new Constants.Paths.Folders(),
                ProgramNames = new Constants.ProgramNames(),
                SystemdUnits = new Constants.SystemdUnits(),

                Options = Options.Get(noInit: true),
            };

            var rendered = Smart.Format(template, variablesData);
            return rendered;
        }
    }
}