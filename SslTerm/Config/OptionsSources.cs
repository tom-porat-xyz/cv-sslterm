namespace SslTerm.Config
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json;
    using System.Text.RegularExpressions;

    /// <summary>
    /// Read configuration values from multiple sources.
    ///
    /// Holds the <see cref="ISource{T}"/> interface, along with it's implementations.
    ///
    /// It is intended to serve <see cref="OptionsLoader{Class}"/>.
    /// </summary>
    internal class OptionsSources
    {
        /// <summary>
        /// Represents a source that will be used to populate configuration options values.
        ///
        /// The general idea is:
        /// 1. convert C# names to a name that is natural for the source.
        /// 2. lookup the value in the source.
        /// 3. cast the value to its expected type.
        /// </summary>
        /// <typeparam name="T">generic value type.</typeparam>
        internal interface ISource<T>
        {
            /// <summary>
            /// Renames C# property name (PascalCase) to key name in the source.
            /// </summary>
            /// <param name="optionName">A C# property name to convert.</param>
            /// <returns>Key that will retrieve the property value.</returns>
            public string NameToKey(string optionName);

            /// <summary>
            /// Looks for the key in the source, returns it's value or null.
            /// </summary>
            /// <param name="key">Normalized key name from <see cref="NameToKey(string)"/>.</param>
            /// <returns>This source generic value type (if found) or null.</returns>
            public T GetValue(string key);

            /// <summary>
            /// Casts the generic value to to its intended Type.
            /// </summary>
            /// <param name="value">The value as a generic.</param>
            /// <returns>The value as a string.</returns>
            public string ValueAsString(T value);

            /// <summary>
            /// Casts the generic value to to its intended Type.
            /// </summary>
            /// <param name="value">The value as a generic.</param>
            /// <returns>The value as a list of strings.</returns>
            public string[] ValueAsStringList(T value);

            /// <summary>
            /// Casts the generic value to to its intended Type.
            /// </summary>
            /// <param name="value">The value as a generic.</param>
            /// <returns>The value as a bool.</returns>
            public bool ValueAsBoolean(T value);
        }

        /// <summary>
        /// <see cref="ISource{T}"/> implementation that reads configuration options from environment variables.
        ///
        /// Names are converted to keys, so that "SomeOption" -> "{PREFIX}_SOME_OPTION".
        /// </summary>
        public class Env : ISource<string>
        {
            private string keyPrefix;

            /// <summary>
            /// Initializes a new instance of the <see cref="Env"/> class.
            /// </summary>
            /// <param name="keyPrefix">This prefix will be added to all variable names, prevents collisions with other programs.</param>
            public Env(string keyPrefix)
            {
                var hasPrefix = !string.IsNullOrWhiteSpace(keyPrefix);
                if (hasPrefix && !keyPrefix.EndsWith('_'))
                {
                    keyPrefix = keyPrefix + "_";
                }

                this.keyPrefix = keyPrefix;
            }

            /// <inheritdoc/>
            public string GetValue(string key)
            {
                return Environment.GetEnvironmentVariable(key);
            }

            /// <inheritdoc/>
            public string NameToKey(string optionName)
            {
                optionName = Regex.Replace(optionName, "([a-z])([A-Z])", "$1_$2");
                optionName = this.keyPrefix + optionName;
                optionName = optionName.ToUpper();
                return optionName;
            }

            /// <inheritdoc/>
            public bool ValueAsBoolean(string value)
            {
                var cleanVal = value.ToLower().Trim();
                var isFalse = string.IsNullOrEmpty(cleanVal) || cleanVal == "n" || cleanVal == "no" || cleanVal == "false";
                var convertedValue = !isFalse;
                return convertedValue;
            }

            /// <inheritdoc/>
            public string ValueAsString(string value)
            {
                return value;
            }

            /// <inheritdoc/>
            public string[] ValueAsStringList(string value)
            {
                var words = value.Split(new char[] { ' ', ',', ';' });
                var listItems = words.Select(w => w.Trim()).Where(w => !string.IsNullOrEmpty(w));
                return listItems.ToArray();
            }
        }

        /// <summary>
        /// <see cref="ISource{T}"/> implementation that reads configuration options from a Json file.
        ///
        /// The json structure is expected to be flat.
        ///
        /// Names are converted to keys, so that "SomeOption" -> "some-option".
        /// </summary>
        public class JsonData : ISource<JsonElement?>
        {
            private JsonElement? jsonRoot;

            /// <summary>
            /// Initializes a new instance of the <see cref="JsonData"/> class.
            /// </summary>
            /// <param name="filePath">Path to a json file.</param>
            public JsonData(string filePath)
            {
                JsonElement? root;
                try
                {
                    var stream = File.OpenRead(filePath);
                    var document = JsonDocument.Parse(stream);
                    root = document.RootElement;
                }
                catch (Exception e)
                {
                    Program.LOGGER.Warn("cant read json data from: {filePath} {e}", filePath, e.Message);
                    root = null;
                }

                this.jsonRoot = root;
            }

            /// <summary>Static variation of <see cref="NameToKey(string)"/>.</summary>
            /// <param name="optionName">Name of a C# property to convert to JSON name.</param>
            /// <returns>Name of the option in JSON (LikeThis -> like-this).</returns>
            public static string NormalizeName(string optionName)
            {
                optionName = Regex.Replace(optionName, "([a-z])([A-Z])", "$1-$2");
                optionName = optionName.ToLower();
                return optionName;
            }

            /// <inheritdoc/>
            public JsonElement? GetValue(string key)
            {
                if (this.jsonRoot == null)
                {
                    return null;
                }

                try
                {
                    var valueElement = this.jsonRoot.Value.GetProperty(key);
                    if (valueElement.ValueKind == JsonValueKind.Null)
                    {
                        return null;
                    }

                    return valueElement;
                }
                catch (KeyNotFoundException)
                {
                    return null;
                }
            }

            /// <inheritdoc/>
            public string NameToKey(string optionName)
            {
                return NormalizeName(optionName);
            }

            /// <inheritdoc/>
            public bool ValueAsBoolean(JsonElement? value)
            {
                return value.Value.GetBoolean();
            }

            /// <inheritdoc/>
            public string ValueAsString(JsonElement? value)
            {
                return value.Value.GetString();
            }

            /// <inheritdoc/>
            public string[] ValueAsStringList(JsonElement? value)
            {
                return value.Value.EnumerateArray().Select(arrayItem => arrayItem.GetString()).ToArray();
            }
        }
    }
}
