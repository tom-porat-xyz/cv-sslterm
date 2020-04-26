namespace SslTerm.Config
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;

    /// <summary>
    /// Load values from configuration <see cref="OptionsSources"/>.
    ///
    /// <b>Option definitions are taken from {T}</b>
    ///
    /// * accept any class as {T}.
    /// * {T} must have an empty constructor.
    /// * use reflection to find all of {T} declared properties.
    /// * every property that can be set is now considered a configuration option.
    /// * options that have no defaults (== null) are considered required.
    ///
    /// <b>Usage of this class</b> is with a fluent interface.
    ///
    /// * upon new OptionsLoader init, a new {T} is also initialized.
    /// * chain multiple calls to Load().
    /// * finally call Build() it will ensure all options have values,
    ///   and then return an instance of {T}.
    /// </summary>
    /// <typeparam name="T">Any class that has properties.</typeparam>
    internal class OptionsLoader<T>
        where T : new()
    {
        /// <summary>List of all the relevant properties of {T}.</summary>
        public static readonly PropertyInfo[] Props;
        private T loadedObject;

        static OptionsLoader()
        {
            // use reflection to inspect the generic type
            var allProps = typeof(T).GetProperties();
            var relevantProps = Array.FindAll(allProps, prop => prop.CanWrite);
            Props = relevantProps;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="OptionsLoader{T}"/> class.
        ///
        /// It will operate a new empty instance of {T}.
        /// </summary>
        public OptionsLoader()
        {
            // create new instance (empty constructor)
            this.loadedObject = (T)Activator.CreateInstance(typeof(T));
        }

        /// <summary>
        /// Performs a validation on to ensure all properties are assigned a non-null value.
        ///
        /// It then allows the caller access to the loaded configuration object.
        /// </summary>
        /// <returns>
        /// An instance of the config class, with it's properties populated with values.
        /// </returns>
        /// <exception cref="InvalidOperationException">Thrown if there are missing required values.</exception>
        /// <remarks>
        /// Note that the object is not being cloned.
        /// In other words, all objects returned by a single OptionsLoader will be mutated by calls to Load().
        /// After calling Build() once, throw away the loader, don't call Load() again.
        /// </remarks>
        public T Build()
        {
            var missing = Array.FindAll(Props, prop => prop.GetValue(this.loadedObject) == null);
            if (missing.Length > 0)
            {
                var missingMsg = string.Join<PropertyInfo>(", ", missing);
                throw new InvalidOperationException(string.Format("Missing configuration for: '{0}'", missingMsg));
            }

            return this.loadedObject;
        }

        /// <summary>
        /// Mutates the internal {T} object, assigning values from the source (if applicable).
        ///
        /// It interacts with the source,
        /// finds and loads all the matching keys in the source.
        ///
        /// If a source is not available, it is not expected to throw an exception, instead it should just return nulls.
        ///
        /// This method can be called multiple times, for different sources,
        /// the order of calls to Load determines source precedence (last call overrides earlier calls).
        /// </summary>
        /// <param name="source">A source object, to look for options in it.</param>
        /// <typeparam name="TV">Generic value type for ISource, because ISource is generic.</typeparam>
        /// <returns>this instance, for fluent interface.</returns>
        /// <exception cref="InvalidOperationException">when the source contains invalid data.</exception>
        public OptionsLoader<T> Load<TV>(OptionsSources.ISource<TV> source)
        {
            var keys = new Dictionary<PropertyInfo, string>(Props.Length);
            var values = new Dictionary<PropertyInfo, TV>(Props.Length);
            var errors = new Dictionary<PropertyInfo, Exception>(Props.Length);

            foreach (var prop in Props)
            {
                var key = source.NameToKey(prop.Name);
                var value = source.GetValue(key);

                keys.Add(prop, key);
                values.Add(prop, value);
            }

            foreach (var (prop, genericValue) in values)
            {
                if (genericValue == null)
                {
                    continue;
                }

                Type propType = prop.PropertyType;
                object value;
                try
                {
                    // handle all known property types, allowing the ISource to convert/cast it's generic value.
                    if (propType == typeof(bool))
                    {
                        value = source.ValueAsBoolean(genericValue);
                    }
                    else if (propType == typeof(string))
                    {
                        value = source.ValueAsString(genericValue);
                    }
                    else if (propType == typeof(string[]))
                    {
                        value = source.ValueAsStringList(genericValue);
                    }
                    else
                    {
                        throw new NotSupportedException(string.Format("unsupported property type for {0}", prop));
                    }
                }
                catch (InvalidOperationException e)
                {
                    errors.Add(prop, e);
                    continue;
                }

                // assign the value to the property on the instance.
                prop.SetValue(this.loadedObject, value);
            }

            if (errors.Count > 0)
            {
                foreach (var (prop, e) in errors)
                {
                    Program.LOGGER.Fatal(e, "Key: {key}", keys[prop]);
                }

                throw new InvalidOperationException(
                    string.Format(
                        "failed to load config ('{0}') from source '{1}'",
                        typeof(T).Name,
                        source));
            }

            return this;
        }
    }
}
