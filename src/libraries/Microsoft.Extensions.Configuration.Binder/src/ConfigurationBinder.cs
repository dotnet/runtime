// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Internal;

namespace Microsoft.Extensions.Configuration
{
    /// <summary>
    /// Static helper class that allows binding strongly typed objects to configuration values.
    /// </summary>
    public static class ConfigurationBinder
    {
        private const BindingFlags DeclaredOnlyLookup = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        private const string DynamicCodeWarningMessage = "Binding strongly typed objects to configuration values requires generating dynamic code at runtime, for example instantiating generic types.";
        private const string TrimmingWarningMessage = "In case the type is non-primitive, the trimmer cannot statically analyze the object's type so its members may be trimmed.";
        private const string InstanceGetTypeTrimmingWarningMessage = "Cannot statically analyze the type of instance so its members may be trimmed";
        private const string PropertyTrimmingWarningMessage = "Cannot statically analyze property.PropertyType so its members may be trimmed.";

        /// <summary>
        /// Wraps an exception thrown by an <see cref="IConfigurationProvider"/> while reading a value,
        /// so that collection binding can distinguish it from a value-conversion failure and propagate it.
        /// </summary>
        private sealed class ProviderReadException : Exception
        {
            public ProviderReadException(Exception innerException)
                : base(innerException.Message, innerException)
            {
            }
        }

        private readonly struct PropertyBindingData
        {
            private readonly Dictionary<PropertyInfo, PropertyInfo>? _effectiveGetProperties;
            private readonly Dictionary<PropertyInfo, PropertyInfo>? _effectiveSetProperties;
            private readonly Dictionary<PropertyInfo, string>? _configurationKeyNames;
            private readonly HashSet<PropertyInfo>? _ignoredProperties;

            public PropertyBindingData(
                List<PropertyInfo> properties,
                Dictionary<PropertyInfo, PropertyInfo>? effectiveGetProperties,
                Dictionary<PropertyInfo, PropertyInfo>? effectiveSetProperties,
                Dictionary<PropertyInfo, string>? configurationKeyNames,
                HashSet<PropertyInfo>? ignoredProperties)
            {
                Properties = properties;
                _effectiveGetProperties = effectiveGetProperties;
                _effectiveSetProperties = effectiveSetProperties;
                _configurationKeyNames = configurationKeyNames;
                _ignoredProperties = ignoredProperties;
            }

            public List<PropertyInfo> Properties { get; }

            public PropertyInfo? GetEffectiveGetProperty(PropertyInfo property)
            {
                if (property.GetMethod is not null)
                {
                    return property;
                }

                return _effectiveGetProperties?.TryGetValue(property, out PropertyInfo? getProperty) is true
                    ? getProperty
                    : null;
            }

            public PropertyInfo? GetEffectiveSetProperty(PropertyInfo property)
            {
                if (property.SetMethod is not null)
                {
                    return property;
                }

                return _effectiveSetProperties?.TryGetValue(property, out PropertyInfo? setProperty) is true
                    ? setProperty
                    : null;
            }

            public string GetConfigurationKeyName(PropertyInfo property)
            {
                return _configurationKeyNames?.TryGetValue(property, out string? configurationKeyName) is true
                    ? configurationKeyName
                    : property.Name;
            }

            public bool IsIgnored(PropertyInfo property) =>
                _ignoredProperties?.Contains(property) is true;
        }

        /// <summary>
        /// Attempts to bind the configuration instance to a new instance of type T.
        /// If this configuration section has a value, that will be used.
        /// Otherwise binding by matching property names against configuration keys recursively.
        /// </summary>
        /// <typeparam name="T">The type of the new instance to bind.</typeparam>
        /// <param name="configuration">The configuration instance to bind.</param>
        /// <returns>The new instance of T if successful, default(T) otherwise.</returns>
        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        public static T? Get<T>(this IConfiguration configuration)
            => configuration.Get<T>(null);

        /// <summary>
        /// Attempts to bind the configuration instance to a new instance of type T.
        /// If this configuration section has a value, that will be used.
        /// Otherwise binding by matching property names against configuration keys recursively.
        /// </summary>
        /// <typeparam name="T">The type of the new instance to bind.</typeparam>
        /// <param name="configuration">The configuration instance to bind.</param>
        /// <param name="configureOptions">Configures the binder options.</param>
        /// <returns>The new instance of T if successful, default(T) otherwise.</returns>
        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        public static T? Get<T>(this IConfiguration configuration, Action<BinderOptions>? configureOptions)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            object? result = configuration.Get(typeof(T), configureOptions);
            if (result == null)
            {
                return default(T);
            }
            return (T)result;
        }

        /// <summary>
        /// Attempts to bind the configuration instance to a new instance of type T.
        /// If this configuration section has a value, that will be used.
        /// Otherwise binding by matching property names against configuration keys recursively.
        /// </summary>
        /// <param name="configuration">The configuration instance to bind.</param>
        /// <param name="type">The type of the new instance to bind.</param>
        /// <returns>The new instance if successful, null otherwise.</returns>
        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        public static object? Get(this IConfiguration configuration, Type type)
            => configuration.Get(type, null);

        /// <summary>
        /// Attempts to bind the configuration instance to a new instance of type T.
        /// If this configuration section has a value, that will be used.
        /// Otherwise binding by matching property names against configuration keys recursively.
        /// </summary>
        /// <param name="configuration">The configuration instance to bind.</param>
        /// <param name="type">The type of the new instance to bind.</param>
        /// <param name="configureOptions">Configures the binder options.</param>
        /// <returns>The new instance if successful, null otherwise.</returns>
        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        public static object? Get(
            this IConfiguration configuration,
            Type type,
            Action<BinderOptions>? configureOptions)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(type);

            var options = new BinderOptions();
            configureOptions?.Invoke(options);
            var bindingPoint = new BindingPoint();
            try
            {
                BindInstance(type, bindingPoint, config: configuration, options: options, isParentCollection: false);
            }
            catch (ProviderReadException ex)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException!).Throw();
            }
            return bindingPoint.Value;
        }

        /// <summary>
        /// Attempts to bind the given object instance to the configuration section specified by the key by matching property names against configuration keys recursively.
        /// </summary>
        /// <param name="configuration">The configuration instance to bind.</param>
        /// <param name="key">The key of the configuration section to bind.</param>
        /// <param name="instance">The object to bind.</param>
        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(InstanceGetTypeTrimmingWarningMessage)]
        public static void Bind(this IConfiguration configuration, string key, object? instance)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            configuration.GetSection(key).Bind(instance);
        }

        /// <summary>
        /// Attempts to bind the given object instance to configuration values by matching property names against configuration keys recursively.
        /// </summary>
        /// <param name="configuration">The configuration instance to bind.</param>
        /// <param name="instance">The object to bind.</param>
        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(InstanceGetTypeTrimmingWarningMessage)]
        public static void Bind(this IConfiguration configuration, object? instance)
            => configuration.Bind(instance, null);

        /// <summary>
        /// Attempts to bind the given object instance to configuration values by matching property names against configuration keys recursively.
        /// </summary>
        /// <param name="configuration">The configuration instance to bind.</param>
        /// <param name="instance">The object to bind.</param>
        /// <param name="configureOptions">Configures the binder options.</param>
        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(InstanceGetTypeTrimmingWarningMessage)]
        public static void Bind(this IConfiguration configuration, object? instance, Action<BinderOptions>? configureOptions)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            if (instance != null)
            {
                var options = new BinderOptions();
                configureOptions?.Invoke(options);
                var bindingPoint = new BindingPoint(instance, isReadOnly: true);
                try
                {
                    BindInstance(instance.GetType(), bindingPoint, configuration, options, false);
                }
                catch (ProviderReadException ex)
                {
                    ExceptionDispatchInfo.Capture(ex.InnerException!).Throw();
                }
            }
        }

        /// <summary>
        /// Extracts the value with the specified key and converts it to type T.
        /// </summary>
        /// <typeparam name="T">The type to convert the value to.</typeparam>
        /// <param name="configuration">The configuration.</param>
        /// <param name="key">The key of the configuration section's value to convert.</param>
        /// <returns>The converted value.</returns>
        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        public static T? GetValue<T>(this IConfiguration configuration, string key)
        {
            return GetValue(configuration, key, default(T));
        }

        /// <summary>
        /// Extracts the value with the specified key and converts it to type T.
        /// </summary>
        /// <typeparam name="T">The type to convert the value to.</typeparam>
        /// <param name="configuration">The configuration.</param>
        /// <param name="key">The key of the configuration section's value to convert.</param>
        /// <param name="defaultValue">The default value to use if no value is found.</param>
        /// <returns>The converted value.</returns>
        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        [return: NotNullIfNotNull(nameof(defaultValue))]
        public static T? GetValue<T>(this IConfiguration configuration, string key, T defaultValue)
        {
            return (T?)GetValue(configuration, typeof(T), key, defaultValue);
        }

        /// <summary>
        /// Extracts the value with the specified key and converts it to the specified type.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <param name="type">The type to convert the value to.</param>
        /// <param name="key">The key of the configuration section's value to convert.</param>
        /// <returns>The converted value.</returns>
        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        public static object? GetValue(
            this IConfiguration configuration,
            Type type,
            string key)
        {
            return GetValue(configuration, type, key, defaultValue: null);
        }

        /// <summary>
        /// Extracts the value with the specified key and converts it to the specified type.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <param name="type">The type to convert the value to.</param>
        /// <param name="key">The key of the configuration section's value to convert.</param>
        /// <param name="defaultValue">The default value to use if no value is found.</param>
        /// <returns>The converted value.</returns>
        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        [return: NotNullIfNotNull(nameof(defaultValue))]
        public static object? GetValue(
            this IConfiguration configuration,
            Type type, string key,
            object? defaultValue)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(type);

            IConfigurationSection section = configuration.GetSection(key);
            string? value = section.Value;
            if (value != null)
            {
                return ConvertValue(type, value, section.Path);
            }
            return defaultValue;
        }

        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(PropertyTrimmingWarningMessage)]
        private static void BindProperties(object instance, IConfiguration configuration, BinderOptions options, ParameterInfo[]? constructorParameters)
        {
            PropertyBindingData modelProperties = GetAllProperties(instance.GetType());

            if (options.ErrorOnUnknownConfiguration)
            {
                HashSet<string> propertyNames = new(StringComparer.OrdinalIgnoreCase);
                foreach (PropertyInfo property in modelProperties.Properties)
                {
                    propertyNames.Add(modelProperties.GetConfigurationKeyName(property));
                }

                List<string>? missingPropertyNames = null;
                foreach (IConfigurationSection cs in GetChildrenMarkingProviderFailures(configuration))
                {
                    if (!propertyNames.Contains(cs.Key))
                    {
                        (missingPropertyNames ??= new()).Add($"'{cs.Key}'");
                    }
                }

                if (missingPropertyNames != null)
                {
                    throw new InvalidOperationException(SR.Format(SR.Error_MissingConfig,
                        nameof(options.ErrorOnUnknownConfiguration), nameof(BinderOptions), instance.GetType(),
                        string.Join(", ", missingPropertyNames)));
                }
            }

            foreach (PropertyInfo property in modelProperties.Properties)
            {
                if (modelProperties.IsIgnored(property))
                {
                    continue;
                }

                if (constructorParameters is null || !constructorParameters.Any(p => string.Equals(p.Name, property.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    BindProperty(property, in modelProperties, instance, configuration, options);
                }
                else
                {
                    ResetPropertyValue(property, in modelProperties, instance, options);
                }
            }
        }

        /// <summary>
        /// Reset the property value to the value from the property getter. This is useful for properties that have a getter or setters that perform some logic changing the object state.
        /// </summary>
        /// <param name="property">The property to reset.</param>
        /// <param name="properties">The binding metadata for the declaring type's properties.</param>
        /// <param name="instance">The instance to reset the property on.</param>
        /// <param name="options">The binder options.</param>
        /// <remarks>
        /// This method doesn't do any configuration binding. It just resets the property value to the value from the property getter.
        /// This method called only when creating an instance using a primary constructor with parameters names match properties names.
        /// </remarks>
        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(PropertyTrimmingWarningMessage)]
        private static void ResetPropertyValue(PropertyInfo property, in PropertyBindingData properties, object instance, BinderOptions options)
        {
            PropertyInfo? getProperty = properties.GetEffectiveGetProperty(property);
            PropertyInfo? setProperty = properties.GetEffectiveSetProperty(property);

            // We don't support set only, non public, or indexer properties
            if (getProperty?.GetMethod is not MethodInfo getMethod ||
                setProperty?.SetMethod is not MethodInfo setMethod ||
                (!options.BindNonPublicProperties && (!getMethod.IsPublic || !setMethod.IsPublic)) ||
                getMethod.GetParameters().Length > 0)
            {
                return;
            }

            setProperty.SetValue(instance, getProperty.GetValue(instance));
        }

        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(PropertyTrimmingWarningMessage)]
        private static void BindProperty(PropertyInfo property, in PropertyBindingData properties, object instance, IConfiguration config, BinderOptions options)
        {
            PropertyInfo? getProperty = properties.GetEffectiveGetProperty(property);

            // We don't support set only, non public, or indexer properties
            if (getProperty?.GetMethod is not MethodInfo getMethod ||
                (!options.BindNonPublicProperties && !getMethod.IsPublic) ||
                getMethod.GetParameters().Length > 0)
            {
                return;
            }

            PropertyInfo? setProperty = properties.GetEffectiveSetProperty(property);
            MethodInfo? setMethod = setProperty?.SetMethod;

            var propertyBindingPoint = new BindingPoint(
                initialValueProvider: () => getProperty.GetValue(instance),
                isReadOnly: setMethod is null || (!setMethod.IsPublic && !options.BindNonPublicProperties));

            BindInstance(
                property.PropertyType,
                propertyBindingPoint,
                config.GetSection(properties.GetConfigurationKeyName(property)),
                options,
                false);

            // For property binding, there are some cases when HasNewValue is not set in BindingPoint while a non-null Value inside that object can be retrieved from the property getter.
            // As example, when binding a property which not having a configuration entry matching this property and the getter can initialize the Value.
            // It is important to call the property setter as the setters can have a logic adjusting the Value.
            // Otherwise, if the HasNewValue set to true, it means that the property setter should be called anyway as encountering a new value.
            if (!propertyBindingPoint.IsReadOnly && (propertyBindingPoint.Value is not null || propertyBindingPoint.HasNewValue))
            {
                Debug.Assert(setProperty is not null);
                setProperty.SetValue(instance, propertyBindingPoint.Value);
            }
        }

        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        private static void BindInstance(
            Type type,
            BindingPoint bindingPoint,
            IConfiguration config,
            BinderOptions options,
            bool isParentCollection)
        {
            // if binding IConfigurationSection, break early
            if (type == typeof(IConfigurationSection))
            {
                bindingPoint.TrySetValue(config);
                return;
            }

            if (config is null)
            {
                return;
            }

            IConfigurationSection? section;
            string? configValue;
            bool isConfigurationExist;

            try
            {
                if (config is ConfigurationSection configSection)
                {
                    section = configSection;
                    isConfigurationExist = configSection.TryGetValue(key: null, out configValue);
                }
                else
                {
                    section = config as IConfigurationSection;
                    configValue = section?.Value;
                    isConfigurationExist = configValue != null;
                }
            }
            catch (Exception ex)
            {
                // Mark failures coming from the configuration provider so that collection
                // binding can distinguish them from value-conversion failures. The marker is
                // unwrapped at the public API boundary, so nested collections and property
                // paths propagate the original exception unchanged.
                throw new ProviderReadException(ex);
            }

            if (isConfigurationExist && TryConvertValue(type, configValue, section?.Path, out object? convertedValue, out Exception? error))
            {
                if (error != null)
                {
                    throw error;
                }

                if (type == typeof(byte[]) && bindingPoint.Value is byte[] byteArray && byteArray.Length > 0)
                {
                    if (convertedValue is byte[] convertedByteArray && convertedByteArray.Length > 0)
                    {
                        Array a = Array.CreateInstance(type.GetElementType()!, byteArray.Length + convertedByteArray.Length);
                        Array.Copy(byteArray, a, byteArray.Length);
                        Array.Copy(convertedByteArray, 0, a, byteArray.Length, convertedByteArray.Length);
                        bindingPoint.TrySetValue(a);
                    }
                    return;
                }

                // Leaf nodes are always reinitialized
                bindingPoint.TrySetValue(convertedValue);
                return;
            }

            // A scalar collection element that has children but no scalar value cannot be
            // converted. Skip it instead of adding a default-valued element, matching the
            // source-generated binder (https://github.com/dotnet/runtime/issues/136974).
            if (isParentCollection &&
                !isConfigurationExist &&
                IsScalarElementType(type))
            {
                return;
            }

            if (GetChildrenMarkingProviderFailures(config).Any())
            {
                // for arrays and read-only list-like interfaces, we concatenate on to what is already there, if we can
                if (type.IsArray || IsImmutableArrayCompatibleInterface(type))
                {
                    if (!bindingPoint.IsReadOnly)
                    {
                        bindingPoint.SetValue(BindArray(type, (IEnumerable?)bindingPoint.Value, config, options));
                    }

                    // for getter-only collection properties that we can't add to, nothing more we can do
                    return;
                }

                // -----------------------------------------------------------------------------------------------------------------------------
                //                  |  bindingPoint |  bindingPoint |
                //     Interface    |     Value     |   IsReadOnly  |  Behavior
                // -----------------------------------------------------------------------------------------------------------------------------
                //  ISet<T>         |   not null    |  true/false   | Use the Value instance to populate the configuration
                //  ISet<T>         |     null      |     false     | Create HashSet<T> instance to populate the configuration
                //  ISet<T>         |     null      |     true      | nothing
                //  IReadOnlySet<T> | null/not null |     false     | Create HashSet<T> instance, copy over existing values, and populate the configuration
                //  IReadOnlySet<T> | null/not null |     true      | nothing
                // -----------------------------------------------------------------------------------------------------------------------------
                if (TypeIsASetInterface(type))
                {
                    if (!bindingPoint.IsReadOnly || bindingPoint.Value is not null)
                    {
                        object? newValue = BindSet(type, (IEnumerable?)bindingPoint.Value, config, options);
                        if (!bindingPoint.IsReadOnly && newValue != null)
                        {
                            bindingPoint.SetValue(newValue);
                        }
                    }

                    return;
                }

                // -----------------------------------------------------------------------------------------------------------------------------
                //                         |  bindingPoint |  bindingPoint |
                //       Interface         |     Value     |   IsReadOnly  |  Behavior
                // -----------------------------------------------------------------------------------------------------------------------------
                //  IDictionary<T>         |   not null    |  true/false   | Use the Value instance to populate the configuration
                //  IDictionary<T>         |     null      |     false     | Create Dictionary<T> instance to populate the configuration
                //  IDictionary<T>         |     null      |     true      | nothing
                //  IReadOnlyDictionary<T> | null/not null |     false     | Create Dictionary<K,V> instance, copy over existing values, and populate the configuration
                //  IReadOnlyDictionary<T> | null/not null |     true      | nothing
                // -----------------------------------------------------------------------------------------------------------------------------
                if (TypeIsADictionaryInterface(type))
                {
                    if (!bindingPoint.IsReadOnly || bindingPoint.Value is not null)
                    {
                        object? newValue = BindDictionaryInterface(bindingPoint.Value, type, config, options);
                        if (!bindingPoint.IsReadOnly && newValue != null)
                        {
                            bindingPoint.SetValue(newValue);
                        }
                    }

                    return;
                }

                ParameterInfo[]? constructorParameters = null;

                // If we don't have an instance, try to create one
                if (bindingPoint.Value is null)
                {
                    // if the binding point doesn't let us set a new instance, there's nothing more we can do
                    if (bindingPoint.IsReadOnly)
                    {
                        return;
                    }

                    Type? interfaceGenericType = type.IsInterface && type.IsConstructedGenericType ? type.GetGenericTypeDefinition() : null;

                    if (interfaceGenericType is not null &&
                        (interfaceGenericType == typeof(ICollection<>) || interfaceGenericType == typeof(IList<>)))
                    {
                        // For ICollection<T> and IList<T> we bind them to mutable List<T> type.
                        Type genericType = typeof(List<>).MakeGenericType(type.GenericTypeArguments);
                        bindingPoint.SetValue(Activator.CreateInstance(genericType));
                    }
                    else
                    {
                        bindingPoint.SetValue(CreateInstance(type, config, options, out constructorParameters));
                    }
                }

                Debug.Assert(bindingPoint.Value is not null);

                // At this point we know that we have a non-null bindingPoint.Value, we just have to populate the items
                // using the IDictionary<> or ICollection<> interfaces, or properties using reflection.
                Type? dictionaryInterface = FindOpenGenericInterface(typeof(IDictionary<,>), type);

                if (dictionaryInterface != null)
                {
                    BindDictionary(bindingPoint.Value, dictionaryInterface, config, options);
                }
                else
                {
                    Type? collectionInterface = FindOpenGenericInterface(typeof(ICollection<>), type);
                    if (collectionInterface != null)
                    {
                        BindCollection(bindingPoint.Value, collectionInterface, config, options);
                    }
                    else
                    {
                        BindProperties(bindingPoint.Value, config, options, constructorParameters);
                    }
                }
            }
            else
            {
                // Reaching this point indicates that the configuration section is a leaf node with a string value.
                // Typically, configValue will be an empty string if the value in the configuration is empty or null.
                // While configValue could be any other string, we already know it cannot be converted to the required type, as TryConvertValue has already failed.

                if (!string.IsNullOrEmpty(configValue))
                {
                    // If we have a value, but no children, we can't bind it to anything
                    // We already tried calling TryConvertValue and couldn't convert the configuration value to the required type.
                    if (options.ErrorOnUnknownConfiguration)
                    {
                        Debug.Assert(section is not null);
                        throw new InvalidOperationException(SR.Format(SR.Error_FailedBinding, configValue, section.Path, type));
                    }
                }
                else if (!bindingPoint.IsReadOnly && bindingPoint.Value is null)
                {
                    if (isParentCollection)
                    {
                        // Try to create the default instance of the type
                        bindingPoint.TrySetValue(CreateInstance(type, config, options, out _));
                    }
                    else if (isConfigurationExist)
                    {
                        if (type.IsArray || IsIEnumerableInterface(type))
                        {
                            // When having configuration value set to empty string, we create an empty array
                            bindingPoint.TrySetValue(configValue is null ? null : Array.CreateInstance(type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0], 0));
                        }
                        else
                        {
                            bindingPoint.TrySetValue(bindingPoint.Value); // force setting null value
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Create an instance of the specified type.
        /// </summary>
        /// <param name="type">The type to create an instance of.</param>
        /// <param name="config">The configuration to bind to the instance.</param>
        /// <param name="options">The binder options.</param>
        /// <param name="constructorParameters">The parameters of the constructor used to create the instance.</param>
        /// <returns>The created instance.</returns>
        /// <exception cref="InvalidOperationException">If the type cannot be created.</exception>
        /// <remarks>
        /// constructorParameters will not be null only when using a constructor with a parameters which get their values from the configuration
        /// This happen when using types having properties match the constructor parameter names. `record` types are an example.
        /// In such cases we need to carry the parameters list to avoid binding the properties again during BindProperties.
        /// </remarks>
        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(
            "In case type is a Nullable<T>, cannot statically analyze what the underlying type is so its members may be trimmed.")]
        private static object CreateInstance(
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors |
                                        DynamicallyAccessedMemberTypes.NonPublicConstructors)]
            Type type,
            IConfiguration config,
            BinderOptions options,
            out ParameterInfo[]? constructorParameters)
        {
            constructorParameters = null;

            if (type.IsInterface || type.IsAbstract)
            {
                throw new InvalidOperationException(SR.Format(SR.Error_CannotActivateAbstractOrInterface, type));
            }

            ConstructorInfo[] constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);

            bool hasParameterlessConstructor =
                type.IsValueType || constructors.Any(ctor => ctor.GetParameters().Length == 0);

            if (!type.IsValueType && constructors.Length == 0)
            {
                throw new InvalidOperationException(SR.Format(SR.Error_MissingPublicInstanceConstructor, type));
            }

            if (constructors.Length > 1 && !hasParameterlessConstructor)
            {
                throw new InvalidOperationException(SR.Format(SR.Error_MultipleParameterizedConstructors, type));
            }

            if (constructors.Length == 1 && !hasParameterlessConstructor)
            {
                ConstructorInfo constructor = constructors[0];
                ParameterInfo[] parameters = constructor.GetParameters();

                if (!CanBindToTheseConstructorParameters(parameters, out string nameOfInvalidParameter))
                {
                    throw new InvalidOperationException(SR.Format(SR.Error_CannotBindToConstructorParameter, type, nameOfInvalidParameter));
                }


                PropertyBindingData properties = GetAllProperties(type);

                if (!DoAllParametersHaveEquivalentProperties(parameters, in properties, out string nameOfInvalidParameters))
                {
                    throw new InvalidOperationException(SR.Format(SR.Error_ConstructorParametersDoNotMatchProperties, type, nameOfInvalidParameters));
                }

                object?[] parameterValues = new object?[parameters.Length];

                for (int index = 0; index < parameters.Length; index++)
                {
                    parameterValues[index] = BindParameter(parameters[index], type, config, options);
                }

                constructorParameters = parameters;

                return constructor.Invoke(parameterValues);
            }

            object? instance;
            try
            {
                instance = Activator.CreateInstance(Nullable.GetUnderlyingType(type) ?? type);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(SR.Format(SR.Error_FailedToActivate, type), ex);
            }

            return instance ?? throw new InvalidOperationException(SR.Format(SR.Error_FailedToActivate, type));
        }

        private static bool DoAllParametersHaveEquivalentProperties(
            ParameterInfo[] parameters,
            in PropertyBindingData properties,
            out string missing)
        {
            HashSet<string> propertyNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (PropertyInfo property in properties.Properties)
            {
                if (properties.IsIgnored(property))
                {
                    continue;
                }

                propertyNames.Add(property.Name);
            }

            List<string> missingParameters = new();

            foreach (ParameterInfo parameter in parameters)
            {
                string name = parameter.Name!;
                if (!propertyNames.Contains(name))
                {
                    missingParameters.Add(name);
                }
            }

            missing = string.Join(",", missingParameters);

            return missing.Length == 0;
        }

        private static bool CanBindToTheseConstructorParameters(ParameterInfo[] constructorParameters, out string nameOfInvalidParameter)
        {
            nameOfInvalidParameter = string.Empty;
            foreach (ParameterInfo p in constructorParameters)
            {
                if (p.IsOut || p.IsIn || p.ParameterType.IsByRef)
                {
                    nameOfInvalidParameter = p.Name!; // never null as we're not passed return value parameters: https://learn.microsoft.com/dotnet/api/system.reflection.parameterinfo.name?view=net-6.0#remarks
                    return false;
                }
            }

            return true;
        }

        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode("Cannot statically analyze what the element type is of the value objects in the dictionary so its members may be trimmed.")]
        private static object? BindDictionaryInterface(
            object? source,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties)]
            Type dictionaryType,
            IConfiguration config, BinderOptions options)
        {
            // IDictionary<K,V> is guaranteed to have exactly two parameters
            Type keyType = dictionaryType.GenericTypeArguments[0];
            Type valueType = dictionaryType.GenericTypeArguments[1];
            bool keyTypeIsEnum = keyType.IsEnum;
            bool keyTypeIsInteger =
                keyType == typeof(sbyte) ||
                keyType == typeof(byte) ||
                keyType == typeof(short) ||
                keyType == typeof(ushort) ||
                keyType == typeof(int) ||
                keyType == typeof(uint) ||
                keyType == typeof(long) ||
                keyType == typeof(ulong);

            if (keyType != typeof(string) && !keyTypeIsEnum && !keyTypeIsInteger)
            {
                // We only support string, enum and integer (except nint-IntPtr and nuint-UIntPtr) keys
                return null;
            }

            // addMethod can only be null if dictionaryType is IReadOnlyDictionary<TKey, TValue> rather than IDictionary<TKey, TValue>.
            MethodInfo? addMethod = dictionaryType.GetMethod("Add", DeclaredOnlyLookup);
            if (addMethod is null || source is null)
            {
                dictionaryType = typeof(Dictionary<,>).MakeGenericType(keyType, valueType);
                object? dictionary = Activator.CreateInstance(dictionaryType);
                addMethod = dictionaryType.GetMethod("Add", DeclaredOnlyLookup);

                var orig = source as IEnumerable;
                if (orig is not null)
                {
                    Type kvpType = typeof(KeyValuePair<,>).MakeGenericType(keyType, valueType);
                    PropertyInfo keyMethod = kvpType.GetProperty("Key", DeclaredOnlyLookup)!;
                    PropertyInfo valueMethod = kvpType.GetProperty("Value", DeclaredOnlyLookup)!;
                    object?[] arguments = new object?[2];

                    foreach (object? item in orig)
                    {
                        object? k = keyMethod.GetMethod!.Invoke(item, null);
                        object? v = valueMethod.GetMethod!.Invoke(item, null);
                        arguments[0] = k;
                        arguments[1] = v;
                        addMethod!.Invoke(dictionary, arguments);
                    }
                }

                source = dictionary;
            }

            Debug.Assert(source is not null);
            Debug.Assert(addMethod is not null);

            BindDictionary(source, dictionaryType, config, options);

            return source;
        }

        // Binds and potentially overwrites a dictionary object.
        // This differs from BindDictionaryInterface because this method doesn't clone
        // the dictionary; it sets and/or overwrites values directly.
        // When a user specifies a concrete dictionary or a concrete class implementing IDictionary<,>
        // in their config class, then that value is used as-is. When a user specifies an interface (instantiated)
        // in their config class, then it is cloned to a new dictionary, the same way as other collections.
        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode("Cannot statically analyze what the element type is of the value objects in the dictionary so its members may be trimmed.")]
        private static void BindDictionary(
            object dictionary,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties)]
            Type dictionaryType,
            IConfiguration config, BinderOptions options)
        {
            Debug.Assert(dictionaryType.IsGenericType &&
                         (dictionaryType.GetGenericTypeDefinition() == typeof(IDictionary<,>) || dictionaryType.GetGenericTypeDefinition() == typeof(Dictionary<,>)));

            Type keyType = dictionaryType.GenericTypeArguments[0];
            Type valueType = dictionaryType.GenericTypeArguments[1];
            bool keyTypeIsEnum = keyType.IsEnum;
            bool keyTypeIsInteger =
                keyType == typeof(sbyte) ||
                keyType == typeof(byte) ||
                keyType == typeof(short) ||
                keyType == typeof(ushort) ||
                keyType == typeof(int) ||
                keyType == typeof(uint) ||
                keyType == typeof(long) ||
                keyType == typeof(ulong);

            if (keyType != typeof(string) && !keyTypeIsEnum && !keyTypeIsInteger)
            {
                // We only support string, enum and integer (except nint-IntPtr and nuint-UIntPtr) keys
                return;
            }

            MethodInfo tryGetValue = dictionaryType.GetMethod("TryGetValue", DeclaredOnlyLookup)!;
            PropertyInfo indexerProperty = dictionaryType.GetProperty("Item", DeclaredOnlyLookup)!;

            foreach (IConfigurationSection child in GetChildrenMarkingProviderFailures(config))
            {
                try
                {
                    object key = keyTypeIsEnum ? Enum.Parse(keyType, child.Key, true) :
                        keyTypeIsInteger ? Convert.ChangeType(child.Key, keyType) :
                        child.Key;

                    var valueBindingPoint = new BindingPoint(
                        initialValueProvider: () =>
                        {
                            object?[] tryGetValueArgs = { key, null };
                            return (bool)tryGetValue.Invoke(dictionary, tryGetValueArgs)! ? tryGetValueArgs[1] : null;
                        },
                        isReadOnly: false);
                    BindInstance(
                        type: valueType,
                        bindingPoint: valueBindingPoint,
                        config: child,
                        options: options,
                        true);
                    if (valueBindingPoint.HasNewValue)
                    {
                        indexerProperty.SetValue(dictionary, valueBindingPoint.Value, new object[] { key });
                    }
                }
                catch (Exception ex)
                {
                    if (ex is ProviderReadException)
                    {
                        // Provider failures are not conversion failures. Keep the marker intact
                        // so it propagates through nested collections to the public API boundary,
                        // where it is unwrapped with the original stack trace (issue #136974).
                        throw;
                    }

                    if (options.ErrorOnUnknownConfiguration)
                    {
                        throw new InvalidOperationException(SR.Format(SR.Error_GeneralErrorWhenBinding,
                            nameof(options.ErrorOnUnknownConfiguration)), ex);
                    }
                }
            }
        }

        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode("Cannot statically analyze what the element type is of the object collection so its members may be trimmed.")]
        private static void BindCollection(
            object collection,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
            Type collectionType,
            IConfiguration config, BinderOptions options)
        {
            // ICollection<T> is guaranteed to have exactly one parameter
            Type itemType = collectionType.GenericTypeArguments[0];
            MethodInfo? addMethod = collectionType.GetMethod("Add", DeclaredOnlyLookup);

            foreach (IConfigurationSection section in GetChildrenMarkingProviderFailures(config))
            {
                try
                {
                    BindingPoint itemBindingPoint = new();
                    BindInstance(
                        type: itemType,
                        bindingPoint: itemBindingPoint,
                        config: section,
                        options: options,
                        true);
                    if (itemBindingPoint.HasNewValue)
                    {
                        addMethod?.Invoke(collection, new[] { itemBindingPoint.Value });
                    }
                }
                catch (Exception ex)
                {
                    if (ex is ProviderReadException)
                    {
                        // Provider failures are not conversion failures. Keep the marker intact
                        // so it propagates through nested collections to the public API boundary,
                        // where it is unwrapped with the original stack trace (issue #136974).
                        throw;
                    }

                    if (options.ErrorOnUnknownConfiguration)
                    {
                        throw new InvalidOperationException(SR.Format(SR.Error_GeneralErrorWhenBinding,
                            nameof(options.ErrorOnUnknownConfiguration)), ex);
                    }

                }
            }
        }

        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode("Cannot statically analyze what the element type is of the Array so its members may be trimmed.")]
        private static Array BindArray(Type type, IEnumerable? source, IConfiguration config, BinderOptions options)
        {
            Type elementType;
            if (type.IsArray)
            {
                if (type.GetArrayRank() > 1)
                {
                    throw new InvalidOperationException(SR.Format(SR.Error_UnsupportedMultidimensionalArray, type));
                }
                elementType = type.GetElementType()!;
            }
            else // e. g. IEnumerable<T>
            {
                elementType = type.GetGenericArguments()[0];
            }

            var list = new List<object?>();

            if (source != null)
            {
                foreach (object? item in source)
                {
                    list.Add(item);
                }
            }

            foreach (IConfigurationSection section in GetChildrenMarkingProviderFailures(config))
            {
                var itemBindingPoint = new BindingPoint();
                try
                {
                    BindInstance(
                        type: elementType,
                        bindingPoint: itemBindingPoint,
                        config: section,
                        options: options,
                        isParentCollection: true);
                    if (itemBindingPoint.HasNewValue)
                    {
                        list.Add(itemBindingPoint.Value);
                    }
                }
                catch (Exception ex)
                {
                    if (ex is ProviderReadException)
                    {
                        // Provider failures are not conversion failures. Keep the marker intact
                        // so it propagates through nested collections to the public API boundary,
                        // where it is unwrapped with the original stack trace (issue #136974).
                        throw;
                    }

                    if (options.ErrorOnUnknownConfiguration)
                    {
                        throw new InvalidOperationException(SR.Format(SR.Error_GeneralErrorWhenBinding,
                            nameof(options.ErrorOnUnknownConfiguration)), ex);
                    }
                }
            }

            Array result = Array.CreateInstance(elementType, list.Count);
            ((IList)list).CopyTo(result, 0);
            return result;
        }

        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode("Cannot statically analyze what the element type is of the Array so its members may be trimmed.")]
        private static object? BindSet(Type type, IEnumerable? source, IConfiguration config, BinderOptions options)
        {
            Type elementType = type.GetGenericArguments()[0];

            bool elementTypeIsEnum = elementType.IsEnum;

            if (elementType != typeof(string) && !elementTypeIsEnum)
            {
                // We only support string and enum keys
                return null;
            }

            object?[] arguments = new object?[1];
            // addMethod can only be null if type is IReadOnlySet<T> rather than ISet<T>.
            MethodInfo? addMethod = type.GetMethod("Add", DeclaredOnlyLookup);
            if (addMethod is null || source is null)
            {
                Type genericType = typeof(HashSet<>).MakeGenericType(elementType);
                object instance = Activator.CreateInstance(genericType)!;
                addMethod = genericType.GetMethod("Add", DeclaredOnlyLookup);

                if (source != null)
                {
                    foreach (object? item in source)
                    {
                        arguments[0] = item;
                        addMethod!.Invoke(instance, arguments);
                    }
                }

                source = (IEnumerable)instance;
            }

            Debug.Assert(source is not null);
            Debug.Assert(addMethod is not null);

            foreach (IConfigurationSection section in GetChildrenMarkingProviderFailures(config))
            {
                var itemBindingPoint = new BindingPoint();
                try
                {
                    BindInstance(
                        type: elementType,
                        bindingPoint: itemBindingPoint,
                        config: section,
                        options: options,
                        true);
                    if (itemBindingPoint.HasNewValue)
                    {
                        arguments[0] = itemBindingPoint.Value;

                        addMethod.Invoke(source, arguments);
                    }
                }
                catch (Exception ex)
                {
                    if (ex is ProviderReadException)
                    {
                        // Provider failures are not conversion failures. Keep the marker intact
                        // so it propagates through nested collections to the public API boundary,
                        // where it is unwrapped with the original stack trace (issue #136974).
                        throw;
                    }

                    if (options.ErrorOnUnknownConfiguration)
                    {
                        throw new InvalidOperationException(SR.Format(SR.Error_GeneralErrorWhenBinding,
                            nameof(options.ErrorOnUnknownConfiguration)), ex);
                    }
                }
            }

            return source;
        }

        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        private static bool TryConvertValue(
            Type type,
            string? value, string? path, out object? result, out Exception? error)
        {
            error = null;
            result = null;
            if (type == typeof(object))
            {
                result = value;
                return true;
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>))
            {
                if (string.IsNullOrEmpty(value))
                {
                    return true;
                }
                return TryConvertValue(Nullable.GetUnderlyingType(type)!, value, path, out result, out error);
            }

            TypeConverter converter = TypeDescriptor.GetConverter(type);
            if (converter.CanConvertFrom(typeof(string)))
            {
                try
                {
                    if (value is not null)
                    {
                        result = converter.ConvertFromInvariantString(value);
                    }
                }
                catch (Exception ex)
                {
                    error = new InvalidOperationException(SR.Format(SR.Error_FailedBinding, value, path, type), ex);
                }
                return true;
            }

            if (type == typeof(byte[]))
            {
                try
                {
                    if (value is not null )
                    {
                        result = value == string.Empty ? Array.Empty<byte>() : Convert.FromBase64String(value);
                    }
                }
                catch (FormatException ex)
                {
                    error = new InvalidOperationException(SR.Format(SR.Error_FailedBinding, value, path, type), ex);
                }
                return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether a collection element type is scalar, meaning it can only be
        /// bound from the section value and not from child keys. This mirrors the
        /// source-generated binder's StringParsableTypeKind classification.
        /// </summary>
        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2070",
            Justification = "The calling BindInstance is already marked RequiresUnreferencedCode.")]
        [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2067",
            Justification = "The calling BindInstance is already marked RequiresUnreferencedCode.")]
        private static bool IsScalarElementType(Type type)
        {
            // The source-generated binder unwraps Nullable<T> to its underlying type when
            // classifying element types. Do the same so that Nullable<ComplexType> is
            // treated as a complex type rather than a scalar element.
            Type effectiveType = Nullable.GetUnderlyingType(type) ?? type;

            // These match the source-generated binder's IsParsableFromString classification,
            // including types whose TypeConverter does not support string conversion.
            TypeCode typeCode = Type.GetTypeCode(effectiveType);
            if (typeCode is not TypeCode.Object)
            {
                return true;
            }

            if (effectiveType.IsEnum ||
                effectiveType == typeof(object) ||
                effectiveType == typeof(byte[]) ||
                effectiveType == typeof(Guid) ||
                effectiveType == typeof(Version) ||
                effectiveType == typeof(Uri) ||
                effectiveType == typeof(TimeSpan) ||
                effectiveType == typeof(DateTimeOffset) ||
                effectiveType == typeof(CultureInfo))
            {
                return true;
            }

#if NET
            // These are also ParsableFromStringSpec in the source-generated binder. They have
            // parameterized constructors, so they must be listed before the complex-type check.
            if (effectiveType == typeof(DateOnly) ||
                effectiveType == typeof(TimeOnly) ||
                effectiveType == typeof(Int128) ||
                effectiveType == typeof(UInt128) ||
                effectiveType == typeof(Half))
            {
                return true;
            }
#endif

            // A type with writable instance properties, or with a parameterized constructor
            // that the binder can use, is a complex type bound from child keys.
            if (effectiveType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Any(p => p.SetMethod is not null) ||
                effectiveType.GetConstructors().Any(c => c.GetParameters().Length > 0))
            {
                return false;
            }

            // Remaining types that are convertible from a string are scalar. A TypeConverter
            // that throws from CanConvertFrom indicates a complex type that must be bound
            // from child keys.
            try
            {
                return TypeDescriptor.GetConverter(effectiveType).CanConvertFrom(typeof(string));
            }
            catch (NotImplementedException)
            {
                return false;
            }
        }

        /// <summary>
        /// Enumerates configuration children, marking failures from the provider while
        /// enumerating so they are not mistaken for value-conversion failures.
        /// </summary>
        private static IEnumerable<IConfigurationSection> GetChildrenMarkingProviderFailures(IConfiguration config)
        {
            IEnumerator<IConfigurationSection> enumerator;
            try
            {
                enumerator = config.GetChildren().GetEnumerator();
            }
            catch (Exception ex)
            {
                throw new ProviderReadException(ex);
            }

            using (enumerator)
            {
                while (true)
                {
                    bool moved;
                    try
                    {
                        moved = enumerator.MoveNext();
                    }
                    catch (Exception ex)
                    {
                        throw new ProviderReadException(ex);
                    }

                    if (!moved)
                    {
                        yield break;
                    }

                    yield return enumerator.Current;
                }
            }
        }

        [RequiresUnreferencedCode(TrimmingWarningMessage)]
        private static object? ConvertValue(
            Type type,
            string value, string? path)
        {
            TryConvertValue(type, value, path, out object? result, out Exception? error);
            if (error != null)
            {
                throw error;
            }
            return result;
        }

        private static bool TypeIsADictionaryInterface(Type type)
        {
            if (!type.IsInterface || !type.IsConstructedGenericType) { return false; }

            Type genericTypeDefinition = type.GetGenericTypeDefinition();
            return genericTypeDefinition == typeof(IDictionary<,>)
                || genericTypeDefinition == typeof(IReadOnlyDictionary<,>);
        }

        private static bool IsImmutableArrayCompatibleInterface(Type type)
        {
            if (!type.IsInterface || !type.IsConstructedGenericType) { return false; }

            Type genericTypeDefinition = type.GetGenericTypeDefinition();
            return genericTypeDefinition == typeof(IEnumerable<>)
                || genericTypeDefinition == typeof(IReadOnlyCollection<>)
                || genericTypeDefinition == typeof(IReadOnlyList<>);
        }

        private static bool IsIEnumerableInterface(Type type)
            => type.IsInterface && type.IsConstructedGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>);

        private static bool CanBeNull(Type type)
            => !type.IsValueType || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>));

        private static bool TypeIsASetInterface(Type type)
        {
            if (!type.IsInterface || !type.IsConstructedGenericType) { return false; }

            Type genericTypeDefinition = type.GetGenericTypeDefinition();
            return genericTypeDefinition == typeof(ISet<>)
#if NET
                   || genericTypeDefinition == typeof(IReadOnlySet<>)
#endif
                   ;
        }

        private static Type? FindOpenGenericInterface(
            Type expected,
            Type actual)
        {
            if (actual.IsGenericType &&
                actual.GetGenericTypeDefinition() == expected)
            {
                return actual;
            }

            Type[] interfaces = actual.GetInterfacesWithSameMetadataDefinitionAs(expected);
            return interfaces.Length > 0 ? interfaces[0] : null;
        }

        [RequiresUnreferencedCode(PropertyTrimmingWarningMessage)]
        private static PropertyBindingData GetAllProperties(
#if NET
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)]
#else
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
#endif
            Type type)
        {
            var allProperties = new List<PropertyInfo>();
            Dictionary<PropertyInfo, PropertyInfo>? effectiveGetProperties = null;
            Dictionary<PropertyInfo, PropertyInfo>? effectiveSetProperties = null;
            Dictionary<PropertyInfo, string>? configurationKeyNames = null;
            HashSet<PropertyInfo>? ignoredProperties = null;

            // Tracks the base-definition of every virtual get/set accessor already associated with a
            // kept property, so that a base declaration of the same virtual property is recognized as
            // a duplicate even when the derived override only re-declares one of the two accessors.
            HashSet<MethodInfo>? virtualAccessors = null;

            Type baseType = type;
            while (baseType != typeof(object))
            {
                PropertyInfo[] properties = baseType.GetProperties(DeclaredOnlyLookup);

                foreach (PropertyInfo property in properties)
                {
                    // Indexers are not bindable properties.
                    if (property.GetIndexParameters().Length > 0)
                    {
                        continue;
                    }

                    PropertyInfo? getProperty = GetEffectiveProperty(property, getter: true);
                    PropertyInfo? setProperty = GetEffectiveProperty(property, getter: false);
                    GetVirtualAccessorBaseDefinitions(getProperty, setProperty, out MethodInfo? getBaseDefinition, out MethodInfo? setBaseDefinition);

                    bool addProperty = getBaseDefinition is null && setBaseDefinition is null;
                    if (!addProperty)
                    {
                        virtualAccessors ??= new();
                        addProperty = !((getBaseDefinition is not null && virtualAccessors.Contains(getBaseDefinition)) ||
                            (setBaseDefinition is not null && virtualAccessors.Contains(setBaseDefinition)));

                        if (getBaseDefinition is not null)
                        {
                            virtualAccessors.Add(getBaseDefinition);
                        }

                        if (setBaseDefinition is not null)
                        {
                            virtualAccessors.Add(setBaseDefinition);
                        }
                    }

                    if (!addProperty)
                    {
                        continue;
                    }

                    // The most-derived declaration of a virtual property is seen first, so its metadata
                    // takes precedence. Missing accessors and inherited metadata are resolved once here
                    // and reused by all subsequent binding operations.
                    allProperties.Add(property);

                    if (getProperty is not null && getProperty != property)
                    {
                        (effectiveGetProperties ??= new())[property] = getProperty;
                    }

                    if (setProperty is not null && setProperty != property)
                    {
                        (effectiveSetProperties ??= new())[property] = setProperty;
                    }

                    GetPropertyMetadata(
                        property,
                        getBaseDefinition,
                        setBaseDefinition,
                        out string configurationKeyName,
                        out bool isIgnored);

                    if (!string.Equals(configurationKeyName, property.Name, StringComparison.Ordinal))
                    {
                        (configurationKeyNames ??= new())[property] = configurationKeyName;
                    }

                    if (isIgnored)
                    {
                        (ignoredProperties ??= new()).Add(property);
                    }
                }

                baseType = baseType.BaseType!;
            }

            return new PropertyBindingData(
                allProperties,
                effectiveGetProperties,
                effectiveSetProperties,
                configurationKeyNames,
                ignoredProperties);
        }

        /// <summary>
        /// Returns the property declaration that supplies the requested accessor (getter or setter) for
        /// <paramref name="property"/>. If <paramref name="property"/> doesn't declare that accessor
        /// itself, the override chain of its other accessor is followed until a declaration containing
        /// the requested accessor is found.
        /// </summary>
        [RequiresUnreferencedCode(PropertyTrimmingWarningMessage)]
        private static PropertyInfo? GetEffectiveProperty(PropertyInfo property, bool getter)
        {
            MethodInfo? accessor = getter ? property.GetMethod : property.SetMethod;
            if (accessor is not null)
            {
                return property;
            }

            MethodInfo? declaredAccessor = getter ? property.SetMethod : property.GetMethod;
            if (declaredAccessor is null || !declaredAccessor.IsVirtual || property.DeclaringType is null)
            {
                return null;
            }

            MethodInfo declaredAccessorBaseDefinition = declaredAccessor.GetBaseDefinition();

            for (Type? baseType = property.DeclaringType.BaseType; baseType is not null && baseType != typeof(object); baseType = baseType.BaseType)
            {
                PropertyInfo? candidate = GetDeclaredProperty(baseType, property.Name);
                if (candidate is null)
                {
                    continue;
                }

                MethodInfo? candidateDeclaredAccessor = getter ? candidate.SetMethod : candidate.GetMethod;
                if (candidateDeclaredAccessor?.GetBaseDefinition() != declaredAccessorBaseDefinition)
                {
                    continue;
                }

                if ((getter ? candidate.GetMethod : candidate.SetMethod) is not null)
                {
                    return candidate;
                }
            }

            return null;
        }

        private static void GetVirtualAccessorBaseDefinitions(
            PropertyInfo? getProperty,
            PropertyInfo? setProperty,
            out MethodInfo? getBaseDefinition,
            out MethodInfo? setBaseDefinition)
        {
            MethodInfo? getMethod = getProperty?.GetMethod;
            MethodInfo? setMethod = setProperty?.SetMethod;
            getBaseDefinition = getMethod?.IsVirtual == true ? getMethod.GetBaseDefinition() : null;
            setBaseDefinition = setMethod?.IsVirtual == true ? setMethod.GetBaseDefinition() : null;
        }

        [RequiresUnreferencedCode(PropertyTrimmingWarningMessage)]
        private static void GetPropertyMetadata(
            PropertyInfo property,
            MethodInfo? getBaseDefinition,
            MethodInfo? setBaseDefinition,
            out string configurationKeyName,
            out bool isIgnored)
        {
            isIgnored = property.IsDefined(typeof(ConfigurationIgnoreAttribute), inherit: false);
            ConfigurationKeyNameAttribute? configurationKeyNameAttribute =
                property.GetCustomAttribute<ConfigurationKeyNameAttribute>(inherit: false);

            // Property attribute inheritance follows a single accessor chain. Match either virtual
            // accessor slot so metadata on a partial override is not skipped.
            if ((!isIgnored || configurationKeyNameAttribute is null) &&
                (getBaseDefinition is not null || setBaseDefinition is not null) &&
                property.DeclaringType is not null)
            {
                for (Type? baseType = property.DeclaringType.BaseType; baseType is not null && baseType != typeof(object); baseType = baseType.BaseType)
                {
                    PropertyInfo? candidate = GetDeclaredProperty(baseType, property.Name);
                    if (candidate is null ||
                        !MatchesVirtualProperty(candidate, getBaseDefinition, setBaseDefinition))
                    {
                        continue;
                    }

                    if (!isIgnored)
                    {
                        isIgnored = candidate.IsDefined(typeof(ConfigurationIgnoreAttribute), inherit: false);
                    }

                    configurationKeyNameAttribute ??=
                        candidate.GetCustomAttribute<ConfigurationKeyNameAttribute>(inherit: false);

                    if (isIgnored && configurationKeyNameAttribute is not null)
                    {
                        break;
                    }
                }
            }

            string? name = configurationKeyNameAttribute?.Name;
            configurationKeyName = !string.IsNullOrWhiteSpace(name) ? name : property.Name;
        }

        [RequiresUnreferencedCode(PropertyTrimmingWarningMessage)]
        private static PropertyInfo? GetDeclaredProperty(Type type, string name) =>
            type.GetProperty(
                name,
                DeclaredOnlyLookup,
                binder: null,
                returnType: null,
                types: Type.EmptyTypes,
                modifiers: null);

        private static bool MatchesVirtualProperty(
            PropertyInfo property,
            MethodInfo? getBaseDefinition,
            MethodInfo? setBaseDefinition)
        {
            MethodInfo? getMethod = property.GetMethod;
            MethodInfo? setMethod = property.SetMethod;
            return (getBaseDefinition is not null &&
                    getMethod?.IsVirtual == true &&
                    getMethod.GetBaseDefinition() == getBaseDefinition) ||
                (setBaseDefinition is not null &&
                    setMethod?.IsVirtual == true &&
                    setMethod.GetBaseDefinition() == setBaseDefinition);
        }

        [RequiresDynamicCode(DynamicCodeWarningMessage)]
        [RequiresUnreferencedCode(PropertyTrimmingWarningMessage)]
        private static object? BindParameter(ParameterInfo parameter, Type type, IConfiguration config,
            BinderOptions options)
        {
            string? parameterName = parameter.Name;

            if (parameterName is null)
            {
                throw new InvalidOperationException(SR.Format(SR.Error_ParameterBeingBoundToIsUnnamed, type));
            }

            var propertyBindingPoint = new BindingPoint(isReadOnly: false);

            BindInstance(
                parameter.ParameterType,
                propertyBindingPoint,
                config.GetSection(parameterName),
                options,
                false);

            if (propertyBindingPoint.Value is null)
            {
                if (ParameterDefaultValue.TryGetDefaultValue(parameter, out object? defaultValue))
                {
                    return defaultValue;
                }

                if (!CanBeNull(parameter.ParameterType))
                {
                    throw new InvalidOperationException(SR.Format(SR.Error_ParameterHasNoMatchingConfig, type, parameterName));
                }
            }

            return propertyBindingPoint.Value;
        }

    }
}
