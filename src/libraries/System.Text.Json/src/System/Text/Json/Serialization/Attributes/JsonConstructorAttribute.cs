// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Text.Json.Serialization
{
    /// <summary>
    /// When placed on a constructor, indicates that the constructor should be used to create
    /// instances of the type on deserialization.
    /// </summary>
    /// <remarks>
    /// For contracts originating from <see cref="Metadata.DefaultJsonTypeInfoResolver"/>,
    /// an annotated parameterless constructor is used to configure <see cref="Metadata.JsonTypeInfo.CreateObject"/>.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Constructor, AllowMultiple = false)]
    public sealed class JsonConstructorAttribute : JsonAttribute
    {
        /// <summary>
        /// Initializes a new instance of <see cref="JsonConstructorAttribute"/>.
        /// </summary>
        public JsonConstructorAttribute() { }
    }
}
