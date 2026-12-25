// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace System.Text.Json.Serialization.Metadata
{
    /// <summary>
    /// Defines polymorphic configuration for a specified base type.
    /// </summary>
    public class JsonPolymorphismOptions
    {
        private DerivedTypeList? _derivedTypes;
        private bool _isConfigured;

        /// <summary>
        /// Creates an empty <see cref="JsonPolymorphismOptions"/> instance.
        /// </summary>
        public JsonPolymorphismOptions()
        {
        }

        /// <summary>
        /// Gets the list of derived types supported in the current polymorphic type configuration.
        /// </summary>
        public IList<JsonDerivedType> DerivedTypes => _derivedTypes ??= new(this);

        /// <summary>
        /// When set to <see langword="true"/>, instructs the serializer to ignore any
        /// unrecognized type discriminator id's and reverts to the contract of the base type.
        /// Otherwise, it will fail the deserialization.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// The parent <see cref="JsonTypeInfo"/> instance has been locked for further modification.
        /// </exception>
        public bool IgnoreUnrecognizedTypeDiscriminators
        {
            get;
            set
            {
                VerifyMutable();
                _isConfigured = true;
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets the behavior when serializing an undeclared derived runtime type.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// The parent <see cref="JsonTypeInfo"/> instance has been locked for further modification.
        /// </exception>
        public JsonUnknownDerivedTypeHandling UnknownDerivedTypeHandling
        {
            get;
            set
            {
                VerifyMutable();
                _isConfigured = true;
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets a custom type discriminator property name for the polymorphic type.
        /// Uses the default '$type' property name if left unset.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// The parent <see cref="JsonTypeInfo"/> instance has been locked for further modification.
        /// </exception>
        [AllowNull]
        public string TypeDiscriminatorPropertyName
        {
            get => field ?? JsonSerializer.TypePropertyName;
            set
            {
                VerifyMutable();
                _isConfigured = true;
                field = value;
            }
        }

        private void VerifyMutable() => DeclaringTypeInfo?.VerifyMutable();

        internal JsonTypeInfo? DeclaringTypeInfo { get; set; }

        internal bool IsEmpty => !_isConfigured && _derivedTypes is not { Count: > 0 };

        /// <summary>
        /// Set when explicit <see cref="JsonPolymorphicAttribute.InferClosedTypePolymorphism"/>
        /// requires converter metadata support for a value-info contract whose derived types were not
        /// populated at runtime (e.g. a source-generated type with a custom converter).
        /// </summary>
        internal bool RequiresConverterMetadataSupport { get; set; }

        internal static JsonPolymorphismOptions? CreateFromAttributeDeclarations(
            Type baseType,
            out JsonPolymorphicAttribute? polymorphicAttribute)
        {
            JsonPolymorphismOptions? options = null;
            polymorphicAttribute = baseType.GetCustomAttribute<JsonPolymorphicAttribute>(inherit: false);

            if (polymorphicAttribute is not null &&
                (polymorphicAttribute.InferClosedTypePolymorphismOrNull is not false ||
                 HasNonDefaultPolymorphismSettings(polymorphicAttribute)))
            {
                // A declaration that explicitly opts out of closed-type inference without specifying any other
                // polymorphism metadata is using JsonPolymorphicAttribute solely to exclude the type from a
                // global opt-in rather than to declare a hierarchy. Leave options null unless explicit
                // JsonDerivedTypeAttribute declarations follow, instead of failing configuration on an empty
                // registration list.
                options = new()
                {
                    IgnoreUnrecognizedTypeDiscriminators = polymorphicAttribute.IgnoreUnrecognizedTypeDiscriminators,
                    UnknownDerivedTypeHandling = polymorphicAttribute.UnknownDerivedTypeHandling,
                    TypeDiscriminatorPropertyName = polymorphicAttribute.TypeDiscriminatorPropertyName,
                };
            }

            foreach (JsonDerivedTypeAttribute attr in baseType.GetCustomAttributes<JsonDerivedTypeAttribute>(inherit: false))
            {
                (options ??= new()).DerivedTypes.Add(new JsonDerivedType(attr.DerivedType, attr.TypeDiscriminator));
            }

            return options;

            static bool HasNonDefaultPolymorphismSettings(JsonPolymorphicAttribute attribute) =>
                attribute.IgnoreUnrecognizedTypeDiscriminators ||
                attribute.TypeClassifier is not null ||
                attribute.TypeDiscriminatorPropertyName is not null ||
                attribute.UnknownDerivedTypeHandling != default;
        }

        private sealed class DerivedTypeList : ConfigurationList<JsonDerivedType>
        {
            private readonly JsonPolymorphismOptions _parent;

            public DerivedTypeList(JsonPolymorphismOptions parent)
            {
                _parent = parent;
            }

            public override bool IsReadOnly => _parent.DeclaringTypeInfo?.IsReadOnly == true;
            protected override void OnCollectionModifying() => _parent.DeclaringTypeInfo?.VerifyMutable();
        }

    }
}
