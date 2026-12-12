// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Xunit;

public static partial class DataContractSerializerTests
{
    private const string ValidationNamespace = "urn:serializer-validation";

    private static string ValidationWrite<T>(T value, bool serializeReadOnlyTypes = false)
    {
        var text = new StringBuilder();
        using (var writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            new DataContractSerializer(typeof(T), new DataContractSerializerSettings
            {
                SerializeReadOnlyTypes = serializeReadOnlyTypes
            }).WriteObject(writer, value);
        }
        return text.ToString();
    }

    [Fact]
    public static void DCS_GetterOnlyMember_RequiresOptInBeforeCallbacks()
    {
        var value = new ValidationReadOnly();
        Assert.Throws<InvalidDataContractException>(() => ValidationWrite(value));
        Assert.Equal(0, value.CallbackCalls);
    }

    [Fact]
    public static void DCS_GetterOnlyMember_OptInAllowsWriteButNotRead()
    {
        var value = new ValidationReadOnly();
        string xml = ValidationWrite(value, serializeReadOnlyTypes: true);
        Assert.Equal("42", XDocument.Parse(xml).Root!.Element(XName.Get("Value", ValidationNamespace))!.Value);
        Assert.Equal(1, value.CallbackCalls);
        using var reader = XmlReader.Create(new StringReader(xml));
        Assert.Throws<InvalidDataContractException>(() => new DataContractSerializer(typeof(ValidationReadOnly)).ReadObject(reader));
    }

    [Fact]
    public static void DCS_ReadOnlyCollection_RequiresOptIn()
    {
        Assert.Throws<InvalidDataContractException>(() => ValidationWrite(new ValidationReadOnlyCollection()));
        Assert.Throws<InvalidDataContractException>(() => ValidationWrite(new ValidationReadOnlyCollectionHolder()));
        Assert.Contains(">7<", ValidationWrite(new ValidationReadOnlyCollection(), serializeReadOnlyTypes: true));
    }

    // No Add method, so the collection contract is read-only.
    public class ValidationReadOnlyCollection : IEnumerable<int>
    {
        public IEnumerator<int> GetEnumerator() { yield return 7; }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [DataContract(Namespace = ValidationNamespace)]
    public class ValidationReadOnlyCollectionHolder
    {
        [DataMember] public ValidationReadOnlyCollection Items = new();
    }

    [DataContract(Name = "Model", Namespace = ValidationNamespace)]
    public class ValidationReadOnly
    {
        public int CallbackCalls;
        [DataMember] public int Value => 42;
        [OnSerializing]
        public void OnSerializing(StreamingContext context)
        {
            CallbackCalls++;
        }
    }
}
