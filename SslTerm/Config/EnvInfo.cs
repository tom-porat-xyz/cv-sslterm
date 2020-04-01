namespace SslTerm.Config
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Text.Json;
    using System.Text.RegularExpressions;

    internal class EnvInfo
    {
        private static EnvInfo loadedInstance = null;

        [Var]
        public string CifsUrl { get; set; }

        [Var(defaultValue: "")]
        public string CifsUser { get; set; }

        [Var(defaultValue: "", hide: true)]
        public string CifsPassword { get; set; }

        [Var(defaultValue: "")]
        public string CifsDomain { get; set; }

        [Var(defaultValue: "3")]
        public string CifsVersion { get; set; }

        [Var]
        public string[] BackendServers { get; set; }

        [Var(defaultValue: false)]
        public bool BackendHttpCheck { get; set; }

        [Var(defaultValue: false)]
        public bool BackendStickySessions { get; set; }

        [Var(defaultValue: new string[0])]
        public string[] SslChallengeServers { get; set; }

        [Var(defaultValue: false)]
        public bool SslChallengeHttpCheck { get; set; }


        public static EnvInfo Get()
        {
            return loadedInstance;
        }

        public static EnvInfo Load()
        {
            loadedInstance = new DynamicConfig<EnvInfo>()
                .AssignJson(LoadJson(Config.SystemInfo.FileEnvInfoHardcoded))
                .AssignEnvironmentVars()
                .AssignJson(LoadJson("/var/run/cloudinit.json"))
                .Build();

            return loadedInstance;
        }

        private static JsonElement? LoadJson(string filePath, Func<JsonElement, JsonElement> getElem = null)
        {
            if (!File.Exists(filePath))
            {
                Program.LOGGER.Warn("not loading EnvInfo configuration (file not found) @ {filePath}", filePath);
                return null;
            }

            var json = JsonDocument.Parse(File.OpenRead(filePath));
            JsonElement elem;
            if (getElem != null)
            {
                elem = getElem.Invoke(json.RootElement);
            }
            else
            {
                elem = json.RootElement;
            }

            Program.LOGGER.Info("loading EnvInfo configuration from JSON file @ {filePath}", filePath);
            return elem;
        }
    }

    internal class DynamicConfig<T>
    {
        private Dictionary<PropertyInfo, Var> vars;
        private T configObj;

        public DynamicConfig()
        {
            // use reflection to inspect the generic type,
            // locate all relevant properties, tagged with the custom attribute
            this.vars = new Dictionary<PropertyInfo, Var>();
            foreach (var prop in typeof(T).GetProperties())
            {
                var varinfo = prop.GetCustomAttribute<Var>();
                if (varinfo == null)
                {
                    continue;
                }
                this.vars.Add(prop, varinfo);
            }

            // create new instance (empty constructor)
            this.configObj = (T)Activator.CreateInstance(typeof(T));

            // assign default values, as declared in the custom attribute
            foreach (var kv in this.vars)
            {
                var prop = kv.Key;
                var varInfo = kv.Value;
                prop.SetValue(this.configObj, varInfo.DefaultValue);
            }
        }

        public T Build()
        {
            // ensure all declared Vars have a value, either by default,
            // or by previous calls to Assign*()
            var missing = new List<string>();
            foreach (var prop in this.vars.Keys)
            {
                if (prop.GetValue(this.configObj) == null)
                {
                    missing.Add(prop.Name);
                }
            }

            if (missing.Count > 0)
            {
                throw new Exception(string.Format("missing configuration: {0}", string.Join(", ", missing)));
            }

            return this.configObj;
        }

        public DynamicConfig<T> AssignJson(JsonElement? json)
        {
            if (!json.HasValue)
            {
                return this;
            }

            return this;
        }

        public DynamicConfig<T> AssignEnvironmentVars()
        {
            foreach (var kv in this.vars)
            {
                var prop = kv.Key;
                var varInfo = kv.Value;

                var envVarName = Regex.Replace(prop.Name, "([a-z])([A-Z])", "$1_$2").ToUpper();
                envVarName = "SSLTERM_" + envVarName;

                var value = (Environment.GetEnvironmentVariable(envVarName));
                if (value == null)
                {
                    continue;
                }

                Type valueType = prop.PropertyType;
                object convertedValue;

                // convert the value into it's type or crash
                if (valueType == typeof(string))
                {
                    convertedValue = value;
                }
                else if (valueType == typeof(string[]))
                {
                    // parse list of items , item can be seperated by space,comma,semicolon
                    convertedValue = Array.FindAll(
                        value.Split(new[] { ',', ' ', ';' }),
                        (string s) => !string.IsNullOrEmpty(s)
                    );
                }
                else if (valueType == typeof(bool))
                {
                    var cleanVal = value.ToLower().Trim();
                    var isFalse = string.IsNullOrEmpty(cleanVal) || cleanVal == "n" || cleanVal == "no" || cleanVal == "false";
                    convertedValue = !isFalse;
                }
                else
                {
                    throw new Exception(string.Format("dont know how to convert environment variables to {0}", valueType));
                }

                prop.SetValue(this.configObj, convertedValue);
            }

            return this;
        }
    }

    internal class Var : Attribute
    {
        public readonly object DefaultValue;
        public readonly bool Hide;

        public Var(
            object defaultValue = null,
            bool hide = false
        )
        {
            this.DefaultValue = defaultValue;
            this.Hide = hide;
        }
    }
}