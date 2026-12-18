// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Build.Framework; // ITaskItem
using Microsoft.Build.Utilities; // Task

namespace ILLink.Tasks
{
    public class CreateRuntimeRootILLinkDescriptorFile : Task
    {
#pragma warning disable SYSLIB1045 // GeneratedRegexAttribute is not available for the .NET Framework target.
        static readonly Regex metasigDefinitionRegex = new Regex(@"^\s*DEFINE_METASIG(?:_T)?\s*\(\s*(IM|SM|GM)\s*\(\s*(\w+)\s*,(.*)\)\s*\)\s*$", RegexOptions.Compiled);
        static readonly Regex metasigTokenRegex = new Regex(@"\w+|\S", RegexOptions.Compiled);
#pragma warning restore SYSLIB1045

        /// <summary>
        ///   The path to namespace.h.
        /// </summary>
        [Required]
        public ITaskItem NamespaceFilePath { get; set; }

        /// <summary>
        ///   The path to mscorlib.h.
        /// </summary>
        [Required]
        public ITaskItem MscorlibFilePath { get; set; }

        /// <summary>
        ///   The path to metasig.h.
        /// </summary>
        [Required]
        public ITaskItem MetasigFilePath { get; set; }

        /// <summary>
        ///   The path to cortypeinfo.h.
        /// </summary>
        [Required]
        public ITaskItem CortypeFilePath { get; set; }

        /// <summary>
        ///   The path to rexcep.h.
        /// </summary>
        [Required]
        public ITaskItem RexcepFilePath { get; set; }

        /// <summary>
        ///   The path to ILLinkTrim.xml.
        /// </summary>
        [Required]
        public ITaskItem ILLinkTrimXmlFilePath { get; set; }

        public ITaskItem[] DefineConstants { get; set; }

        /// <summary>
        ///   The path to the file to generate.
        /// </summary>
        [Required]
        public ITaskItem RuntimeRootDescriptorFilePath { get; set; }

        sealed class ClassMembers
        {
            public bool keepAllFields;
            public HashSet<(string Value, bool IsSignature)> methods;
            public HashSet<string> fields;
        }

        /// <summary>
        /// Helper utility to track feature switch macros in header file
        /// This type is used in a dictionary as a key
        /// </summary>
        readonly struct FeatureSwitchMembers : IEquatable<FeatureSwitchMembers>
        {
            public string Feature { get; }
            public string FeatureValue { get; }
            public string FeatureDefault { get; }
            // Unique value to track the key
            private readonly string _key;

            public FeatureSwitchMembers(string feature, string featureValue, string featureDefault)
            {
                Feature = feature;
                FeatureValue = featureValue;
                FeatureDefault = featureDefault;
                // Use a separator that is not going to be in any of the strings to ensure uniqueness
                _key = feature + ',' + featureValue + ',' + featureDefault;
            }

            public override int GetHashCode()
            {
                return _key.GetHashCode();
            }

            public override bool Equals(object obj)
                => obj is FeatureSwitchMembers inst && Equals(inst);

            public bool Equals(FeatureSwitchMembers fsm)
                => fsm._key == _key;
        }

        readonly Dictionary<string, string> namespaceDictionary = new Dictionary<string, string>();
        readonly Dictionary<string, string> classIdsToClassNames = new Dictionary<string, string>();
        readonly Dictionary<string, ClassMembers> classNamesToClassMembers = new Dictionary<string, ClassMembers>();
        readonly Dictionary<FeatureSwitchMembers, Dictionary<string, ClassMembers>> featureSwitchMembers = new();
        readonly HashSet<string> defineConstants = new HashSet<string>(StringComparer.Ordinal);

        public override bool Execute()
        {
            var namespaceFilePath = NamespaceFilePath.ItemSpec;
            if (!File.Exists(namespaceFilePath))
            {
                Log.LogError($"File '{namespaceFilePath}' doesn't exist.");
                return false;
            }

            var mscorlibFilePath = MscorlibFilePath.ItemSpec;
            if (!File.Exists(mscorlibFilePath))
            {
                Log.LogError($"File '{mscorlibFilePath}' doesn't exist.");
                return false;
            }

            var cortypeFilePath = CortypeFilePath.ItemSpec;
            if (!File.Exists(cortypeFilePath))
            {
                Log.LogError($"File '{cortypeFilePath}' doesn't exist.");
                return false;
            }

            string metasigFilePath = MetasigFilePath.ItemSpec;
            if (!File.Exists(metasigFilePath))
            {
                Log.LogError($"File '{metasigFilePath}' doesn't exist.");
                return false;
            }

            var rexcepFilePath = RexcepFilePath.ItemSpec;
            if (!File.Exists(rexcepFilePath))
            {
                Log.LogError($"File '{rexcepFilePath}' doesn't exist.");
                return false;
            }

            InitializeDefineConstants();

            var iLLinkTrimXmlFilePath = ILLinkTrimXmlFilePath.ItemSpec;
            if (!File.Exists(iLLinkTrimXmlFilePath))
            {
                Log.LogError($"File '{iLLinkTrimXmlFilePath}' doesn't exist.");
                return false;
            }

            ProcessNamespaces(namespaceFilePath);

            ProcessMscorlib(mscorlibFilePath, ReadMetasigs(metasigFilePath));

            ProcessCoreTypes(cortypeFilePath);

            ProcessExceptionTypes(rexcepFilePath);

            if (Log.HasLoggedErrors)
                return false;

            OutputXml(iLLinkTrimXmlFilePath, RuntimeRootDescriptorFilePath.ItemSpec);

            return true;
        }

        void ProcessNamespaces(string namespaceFile)
        {
            foreach (KeyValuePair<string, string> ns in ReadNamespaces(File.ReadLines(namespaceFile)))
                namespaceDictionary[ns.Key] = ns.Value;
        }

        void ProcessMscorlib(string typeFile, Dictionary<string, string> metasigs)
        {
            string[] types = File.ReadAllLines(typeFile);
            var defineTracker = new DefineTracker(defineConstants, message => Log.LogError(message), typeFile);
            string classId;
            FeatureSwitchMembers? currentFeatureSwitch = null;
            var methods = new List<(string Name, string ClassId, string Metasig, FeatureSwitchMembers? Feature)>();

            foreach (string def in types)
            {
                if (defineTracker.ProcessLine(def) || !defineTracker.IsActiveSection)
                    continue;

                //We will handle BEGIN_ILLINK_FEATURE_SWITCH and END_ILLINK_FEATURE_SWITCH
                if (def.StartsWith("BEGIN_ILLINK_FEATURE_SWITCH"))
                {
                    if (currentFeatureSwitch.HasValue)
                    {
                        Log.LogError($"Could not figure out feature switch status in '{typeFile}' for line {def}.");
                    }
                    else
                    {
                        char[] separators = { ',', '(', ')', ' ', '\t', '/' };
                        string[] featureSwitchElements = def.Split(separators, StringSplitOptions.RemoveEmptyEntries);
                        if (featureSwitchElements.Length != 4)
                        {
                            Log.LogError($"BEGIN_ILLINK_FEATURE_SWITCH is not formatted correctly '{typeFile}' for line {def}.");
                            return;
                        }
                        currentFeatureSwitch = new FeatureSwitchMembers(featureSwitchElements[1], featureSwitchElements[2], featureSwitchElements[3]);
                        if (!featureSwitchMembers.ContainsKey(currentFeatureSwitch.Value))
                        {
                            featureSwitchMembers.Add(currentFeatureSwitch.Value, new Dictionary<string, ClassMembers>());
                        }
                    }
                }
                if (def.StartsWith("END_ILLINK_FEATURE_SWITCH"))
                {
                    if (!currentFeatureSwitch.HasValue)
                    {
                        Log.LogError($"Could not figure out feature switch status in '{typeFile}' for line {def}.");
                    }
                    else
                    {
                        currentFeatureSwitch = null;
                    }
                }

                string[] defElements = null;
                if (def.StartsWith("DEFINE_") || def.StartsWith("// DEFINE_"))
                {
                    char[] separators = { ',', '(', ')', ' ', '\t', '/' };
                    defElements = def.Split(separators, StringSplitOptions.RemoveEmptyEntries);
                }

                if (def.StartsWith("DEFINE_CLASS(") || def.StartsWith("// DEFINE_CLASS("))
                {
                    // E.g., DEFINE_CLASS(APP_DOMAIN,            System,                 AppDomain)
                    classId = defElements[1];               // APP_DOMAIN
                    string classNamespace = defElements[2]; // System
                    string className = defElements[3];      // AppDomain
                    AddClass(classNamespace, className, classId, false, currentFeatureSwitch);
                }
                else if (def.StartsWith("DEFINE_CLASS_U("))
                {
                    // E.g., DEFINE_CLASS_U(System,                 AppDomain,      AppDomainBaseObject)
                    string classNamespace = defElements[1]; // System
                    string className = defElements[2];      // AppDomain
                    classId = defElements[3];               // AppDomainBaseObject
                                                            // For these classes the sizes of managed and unmanaged classes and field offsets
                                                            // are compared so we need to preserve all fields.
                    const bool keepAllFields = true;
                    AddClass(classNamespace, className, classId, keepAllFields, currentFeatureSwitch);
                }
                else if (def.StartsWith("DEFINE_FIELD("))
                {
                    // E.g., DEFINE_FIELD(ACCESS_VIOLATION_EXCEPTION, IP,                _ip)
                    classId = defElements[1];          // ACCESS_VIOLATION_EXCEPTION
                    string fieldName = defElements[3]; // _ip
                    AddField(fieldName, classId, currentFeatureSwitch);
                }
                else if (def.StartsWith("DEFINE_METHOD("))
                {
                    // E.g., DEFINE_METHOD(APP_DOMAIN,           ON_ASSEMBLY_LOAD,       OnAssemblyLoadEvent,        IM_Assembly_RetVoid)
                    if (defElements.Length < 5)
                    {
                        Log.LogError($"DEFINE_METHOD is not formatted correctly in '{typeFile}' for line {def}.");
                        continue;
                    }

                    string methodName = defElements[3]; // OnAssemblyLoadEvent
                    classId = defElements[1];           // APP_DOMAIN
                    methods.Add((methodName, classId, defElements[4], currentFeatureSwitch));
                }
                else if (def.StartsWith("DEFINE_PROPERTY(") || def.StartsWith("DEFINE_STATIC_PROPERTY("))
                {
                    // E.g., DEFINE_PROPERTY(ARRAY,              LENGTH,                 Length,                     Int)
                    // or    DEFINE_STATIC_PROPERTY(THREAD,      CURRENT_THREAD,         CurrentThread,              Thread)
                    string propertyName = defElements[3];          // Length or CurrentThread
                    classId = defElements[1];                      // ARRAY or THREAD
                    methods.Add(("get_" + propertyName, classId, "NoSig", currentFeatureSwitch));
                }
                else if (def.StartsWith("DEFINE_SET_PROPERTY("))
                {
                    // E.g., DEFINE_SET_PROPERTY(THREAD,         UI_CULTURE,             CurrentUICulture,           CultureInfo)
                    string propertyName = defElements[3]; // CurrentUICulture
                    classId = defElements[1];             // THREAD
                    methods.Add(("get_" + propertyName, classId, "NoSig", currentFeatureSwitch));
                    methods.Add(("set_" + propertyName, classId, "NoSig", currentFeatureSwitch));
                }
            }

            defineTracker.Complete();

            if (Log.HasLoggedErrors)
                return;

            // A metasig can refer to binder classes that are declared later in corelib.h.
            foreach (var method in methods)
            {
                if (method.Metasig == "NoSig")
                {
                    AddMethod(method.Name, method.ClassId, featureSwitch: method.Feature);
                }
                else if (!metasigs.TryGetValue(method.Metasig, out string body))
                {
                    Log.LogError($"Unknown metasig '{method.Metasig}' for method '{method.ClassId}.{method.Name}' in '{typeFile}'.");
                }
                else if (method.Metasig.StartsWith("GM_", StringComparison.Ordinal))
                {
                    // Descriptor signatures do not encode method generic arity or generic parameter indices.
                    AddMethod(method.Name, method.ClassId, featureSwitch: method.Feature);
                }
                else
                {
                    try
                    {
                        AddMethod(FormatMetasig(method.Name, body), method.ClassId, featureSwitch: method.Feature, isSignature: true);
                    }
                    catch (InvalidDataException ex)
                    {
                        Log.LogError($"Invalid metasig '{method.Metasig}' for method '{method.ClassId}.{method.Name}' in '{typeFile}': {ex.Message}");
                    }
                }
            }
        }

        Dictionary<string, string> ReadMetasigs(string filePath)
        {
            var signatures = new Dictionary<string, string>(StringComparer.Ordinal);
            var defines = new HashSet<string>(defineConstants, StringComparer.Ordinal) { "DEFINE_METASIG" };
            var tracker = new DefineTracker(defines, message => Log.LogError(message), filePath);
            foreach (string line in File.ReadLines(filePath))
            {
                if (tracker.ProcessLine(line) || !tracker.IsActiveSection)
                    continue;

                int comment = line.IndexOf("//", StringComparison.Ordinal);
                string definition = comment < 0 ? line : line.Substring(0, comment);
                Match match = metasigDefinitionRegex.Match(definition);
                if (!match.Success)
                    continue;

                string key = match.Groups[1].Value + "_" + match.Groups[2].Value;
                if (signatures.ContainsKey(key))
                    Log.LogError($"Duplicate metasig '{key}' in '{filePath}'.");
                else
                    signatures.Add(key, match.Groups[3].Value);
            }

            tracker.Complete();
            return signatures;
        }

        string FormatMetasig(string name, string body)
        {
            string[] tokens = metasigTokenRegex.Matches(body).Cast<Match>().Select(match => match.Value).ToArray();
            int position = 0;
            var parameters = new List<string>();
            if (position < tokens.Length && tokens[position] == "_")
                position++;
            else
                while (position < tokens.Length && tokens[position] != ",")
                    parameters.Add(ReadType());

            Expect(",");
            string returnType = ReadType();
            if (position != tokens.Length)
                throw new InvalidDataException($"Unexpected token '{tokens[position]}'.");

            return $"{returnType} {name}({string.Join(",", parameters)})";

            string ReadType()
            {
                string token = ReadToken();
                switch (token)
                {
                    case "C":
                    case "g":
                        Expect("(");
                        string classId = ReadToken();
                        Expect(")");
                        return classIdsToClassNames.TryGetValue(classId, out string className)
                            ? className
                            : throw new InvalidDataException($"Unknown binder class '{classId}'.");

                    case "a":
                    case "P":
                    case "r":
                        Expect("(");
                        string element = ReadType();
                        Expect(")");
                        return element + (token == "a" ? "[]" : token == "P" ? "*" : "&");

                    case "GI":
                        Expect("(");
                        string genericType = ReadType();
                        Expect(",");
                        string count = ReadToken();
                        Expect(",");
                        var arguments = new List<string>();
                        while (position < tokens.Length && tokens[position] != ")")
                            arguments.Add(ReadType());
                        Expect(")");
                        if (!int.TryParse(count, out int arity) || arity == 0 || arguments.Count != arity)
                            throw new InvalidDataException($"Invalid generic argument count '{count}'.");
                        return $"{genericType}<{string.Join(",", arguments)}>";

                    default:
                        return "System." + (token switch
                        {
                            "b" => "Byte",
                            "u" => "Char",
                            "d" => "Double",
                            "f" => "Single",
                            "i" => "Int32",
                            "K" => "UInt32",
                            "I" => "IntPtr",
                            "U" => "UIntPtr",
                            "l" => "Int64",
                            "L" => "UInt64",
                            "h" => "Int16",
                            "H" => "UInt16",
                            "v" => "Void",
                            "B" => "SByte",
                            "F" => "Boolean",
                            "j" => "Object",
                            "s" => "String",
                            "T" => "TypedReference",
                            _ => throw new InvalidDataException($"Unsupported signature token '{token}'.")
                        });
                }
            }

            string ReadToken() => position < tokens.Length ? tokens[position++] :
                throw new InvalidDataException("Unexpected end of signature.");

            void Expect(string expected)
            {
                string token = ReadToken();
                if (token != expected)
                    throw new InvalidDataException($"Expected '{expected}', found '{token}'.");
            }
        }

        public void ProcessCoreTypes(string corTypeFile)
        {
            string[] corTypes = File.ReadAllLines(corTypeFile);
            var defineTracker = new DefineTracker(defineConstants, message => Log.LogError(message), corTypeFile);

            foreach (string def in corTypes)
            {
                if (defineTracker.ProcessLine(def) || !defineTracker.IsActiveSection)
                    continue;

                // E.g., TYPEINFO(ELEMENT_TYPE_VOID,         "System", "Void",          0,              TYPE_GC_NONE,   false,  true,   false,  false,  false) // 0x01
                if (def.StartsWith("TYPEINFO("))
                {
                    char[] separators = { ',', '(', ')', '"', ' ', '\t' };
                    string[] defElements = def.Split(separators, StringSplitOptions.RemoveEmptyEntries);
                    string classId = null;
                    string classNamespace = defElements[2]; // System
                    string className = defElements[3];      // Void
                    AddClass(classNamespace, className, classId);
                }
            }

            defineTracker.Complete();
        }

        public void ProcessExceptionTypes(string excTypeFile)
        {
            string[] excTypes = File.ReadAllLines(excTypeFile);
            var defineTracker = new DefineTracker(defineConstants, message => Log.LogError(message), excTypeFile);

            foreach (string def in excTypes)
            {
                if (defineTracker.ProcessLine(def) || !defineTracker.IsActiveSection)
                    continue;

                // E.g., DEFINE_EXCEPTION(g_InteropNS,          MarshalDirectiveException,      false,  COR_E_MARSHALDIRECTIVE)
                if (def.StartsWith("DEFINE_EXCEPTION("))
                {
                    char[] separators = { ',', '(', ')', ' ', '\t' };
                    string[] defElements = def.Split(separators, StringSplitOptions.RemoveEmptyEntries);
                    string classId = null;
                    string classNamespace = defElements[1]; // g_InteropNS
                    string className = defElements[2];      // MarshalDirectiveException
                    AddClass(classNamespace, className, classId);
                    if (className is "ReflectionTypeLoadException" or "RuntimeWrappedException" or "TargetInvocationException")
                    {
                        AddMethod(".ctor", classId, classNamespace, className);
                    }
                    else
                    {
                        AddMethod("System.Void .ctor()", classId, classNamespace, className, isSignature: true);
                    }
                }
            }

            defineTracker.Complete();
        }

        void OutputXml(string iLLinkTrimXmlFilePath, string outputFileName)
        {
            XmlDocument doc = new XmlDocument();
            using (var sr = new StreamReader(iLLinkTrimXmlFilePath))
            {
                using XmlReader reader = XmlReader.Create(sr, new XmlReaderSettings() { XmlResolver = null });
                doc.Load(reader);
            }

            XmlElement linkerNode = doc["linker"];

            if (featureSwitchMembers.Count > 0)
            {
                foreach ((var fs, var members) in featureSwitchMembers.Select(kv => (kv.Key, kv.Value)))
                {
                    if (members.Count == 0)
                        continue;

                    // <assembly fullname="System.Private.CoreLib" feature="System.Diagnostics.Tracing.EventSource.IsSupported" featurevalue="true" featuredefault="true">
                    XmlElement featureAssemblyNode = doc.CreateElement("assembly");
                    XmlAttribute featureAssemblyFullName = doc.CreateAttribute("fullname");
                    featureAssemblyFullName.Value = "System.Private.CoreLib";
                    featureAssemblyNode.Attributes.Append(featureAssemblyFullName);

                    XmlAttribute featureName = doc.CreateAttribute("feature");
                    featureName.Value = fs.Feature;
                    featureAssemblyNode.Attributes.Append(featureName);

                    XmlAttribute featureValue = doc.CreateAttribute("featurevalue");
                    featureValue.Value = fs.FeatureValue;
                    featureAssemblyNode.Attributes.Append(featureValue);

                    XmlAttribute featureDefault = doc.CreateAttribute("featuredefault");
                    featureDefault.Value = fs.FeatureDefault;
                    featureAssemblyNode.Attributes.Append(featureDefault);

                    foreach (var type in members)
                    {
                        AddXmlTypeNode(doc, featureAssemblyNode, type.Key, type.Value);
                    }
                    linkerNode.AppendChild(featureAssemblyNode);
                }
            }

            XmlNode assemblyNode = linkerNode["assembly"];

            foreach (var type in classNamesToClassMembers)
            {
                AddXmlTypeNode(doc, assemblyNode, type.Key, type.Value);
            }
            doc.Save(outputFileName);
        }

        static void AddXmlTypeNode(XmlDocument doc, XmlNode assemblyNode, string typeName, ClassMembers members)
        {
            XmlElement typeNode = doc.CreateElement("type");
            XmlAttribute typeFullName = doc.CreateAttribute("fullname");
            typeFullName.Value = typeName;
            typeNode.Attributes.Append(typeFullName);

            // We need to keep everyting in System.Runtime.InteropServices.WindowsRuntime and
            // System.Threading.Volatile.
            if (!typeName.StartsWith("System.Runtime.InteropServices.WindowsRuntime") &&
                !typeName.StartsWith("System.Threading.Volatile"))
            {
                if (members.keepAllFields)
                {
                    XmlAttribute preserve = doc.CreateAttribute("preserve");
                    preserve.Value = "fields";
                    typeNode.Attributes.Append(preserve);
                }
                else if ((members.fields == null) && (members.methods == null))
                {
                    XmlAttribute preserve = doc.CreateAttribute("preserve");
                    preserve.Value = "nothing";
                    typeNode.Attributes.Append(preserve);
                }

                if (!members.keepAllFields && (members.fields != null))
                {
                    foreach (string field in members.fields)
                    {
                        XmlElement fieldNode = doc.CreateElement("field");
                        XmlAttribute fieldName = doc.CreateAttribute("name");
                        fieldName.Value = field;
                        fieldNode.Attributes.Append(fieldName);
                        typeNode.AppendChild(fieldNode);
                    }
                }

                if (members.methods != null)
                {
                    foreach (var method in members.methods)
                    {
                        XmlElement methodNode = doc.CreateElement("method");
                        methodNode.SetAttribute(method.IsSignature ? "signature" : "name", method.Value);
                        typeNode.AppendChild(methodNode);
                    }
                }
            }
            assemblyNode.AppendChild(typeNode);
        }


        void AddClass(string classNamespace, string className, string classId, bool keepAllFields = false, FeatureSwitchMembers? featureSwitch = null)
        {
            string fullClassName = GetFullClassName(classNamespace, className);
            if (fullClassName != null)
            {
                if ((classId != null) && (classId != "NoClass"))
                {
                    classIdsToClassNames[classId] = fullClassName;
                }

                ClassMembers members;
                if (!featureSwitch.HasValue)
                {
                    if (!classNamesToClassMembers.TryGetValue(fullClassName, out members))
                    {
                        members = new ClassMembers();
                        classNamesToClassMembers[fullClassName] = members;
                    }
                }
                else
                {
                    Dictionary<string, ClassMembers> currentFeatureSwitchMembers = featureSwitchMembers[featureSwitch.Value];
                    if (!currentFeatureSwitchMembers.TryGetValue(fullClassName, out members))
                    {
                        members = new ClassMembers();
                        currentFeatureSwitchMembers[fullClassName] = members;
                    }
                }
                members.keepAllFields |= keepAllFields;
            }
        }

        void AddField(string fieldName, string classId, FeatureSwitchMembers? featureSwitch = null)
        {
            string className = classIdsToClassNames[classId];
            ClassMembers members;

            if (!featureSwitch.HasValue)
            {
                members = classNamesToClassMembers[className];
            }
            else
            {
                members = featureSwitchMembers[featureSwitch.Value][className];
            }

            members.fields ??= new HashSet<string>();
            members.fields.Add(fieldName);
        }

        void AddMethod(string methodName, string classId, string classNamespace = null, string className = null, FeatureSwitchMembers? featureSwitch = null, bool isSignature = false)
        {
            string fullClassName;
            if (classId != null)
            {
                fullClassName = classIdsToClassNames[classId];
            }
            else
            {
                fullClassName = GetFullClassName(classNamespace, className);
            }

            ClassMembers members;

            if (!featureSwitch.HasValue)
            {
                members = classNamesToClassMembers[fullClassName];
            }
            else
            {
                members = featureSwitchMembers[featureSwitch.Value][fullClassName];
            }

            members.methods ??= new HashSet<(string, bool)>();
            members.methods.Add((methodName, isSignature));
        }

        string GetFullClassName(string classNamespace, string className)
        {
            string prefixToRemove = "g_";
            if (classNamespace.StartsWith(prefixToRemove))
            {
                classNamespace = classNamespace.Substring(prefixToRemove.Length);
            }
            string suffixToRemove = "NS";
            if (classNamespace.EndsWith(suffixToRemove))
            {
                classNamespace = classNamespace.Substring(0, classNamespace.Length - suffixToRemove.Length);
            }

            if ((classNamespace == "NULL") && (className == "NULL"))
            {
                return null;
            }

            if (!namespaceDictionary.ContainsKey(classNamespace))
            {
                Log.LogError($"Unknown namespace '{classNamespace}'.");
            }

            // Convert from the System.Reflection/CoreCLR nested type name format to the IL/Cecil format.
            string classNameWithCecilNestedFormat = className.Replace('+', '/');

            return namespaceDictionary[classNamespace] + "." + classNameWithCecilNestedFormat;
        }

        void InitializeDefineConstants()
        {
            if (DefineConstants is null)
                return;

            foreach (var item in DefineConstants)
                defineConstants.Add(item.ItemSpec.Trim());
        }

#nullable enable
        internal static Dictionary<string, string> ReadNamespaces(IEnumerable<string> lines)
        {
            var namespaces = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string sourceLine in lines)
            {
                string line = sourceLine.Trim();
                if (!line.StartsWith("#define "))
                    continue;

                int commentIndex = line.IndexOf("//", StringComparison.Ordinal);
                if (commentIndex >= 0)
                    line = line.Substring(0, commentIndex);
                char[] separators = { '"', ' ', '\t' };
                string[] elements = line.Split(separators, StringSplitOptions.RemoveEmptyEntries);
                int startIndex = "g_".Length;
                if ((elements.Length != 3 && elements.Length != 4) ||
                    !elements[1].StartsWith("g_", StringComparison.Ordinal) ||
                    !elements[1].EndsWith("NS", StringComparison.Ordinal))
                    throw new InvalidDataException($"Invalid namespace definition: {line}");
                string name = elements[1].Substring(startIndex, elements[1].LastIndexOf('N') - startIndex);
                if (elements.Length == 3)
                {
                    namespaces[name] = elements[2];
                }
                else
                {
                    if (!elements[2].StartsWith("g_", StringComparison.Ordinal) ||
                        !elements[2].EndsWith("NS", StringComparison.Ordinal))
                        throw new InvalidDataException($"Invalid namespace prefix: {line}");
                    string prefix = elements[2].Substring(startIndex, elements[2].LastIndexOf('N') - startIndex);
                    if (!namespaces.TryGetValue(prefix, out string? value))
                        throw new InvalidDataException($"Unknown namespace prefix {prefix}: {line}");
                    namespaces[name] = value + elements[3];
                }
            }

            return namespaces;
        }

        internal sealed class DefineTracker
        {
            readonly HashSet<string> _defineConstants;
            readonly Action<string> _logError;
            readonly string _filePath;
            readonly Stack<bool?> _activeSections = new Stack<bool?>();
            readonly Stack<bool> _elseSections = new Stack<bool>();
            int _lineNumber;

            internal DefineTracker(HashSet<string> defineConstants, Action<string> logError, string filePath)
            {
                _defineConstants = defineConstants;
                _logError = logError;
                _filePath = filePath;
            }

            internal bool ProcessLine(string line)
            {
                _lineNumber++;
                line = line.Trim();
                int commentIndex = line.IndexOf('/');
                if (commentIndex >= 0 && line[0] == '#')
                    line = line.Substring(0, commentIndex).TrimEnd();

                int ifdefLength = 0;
                bool negativeIfDef = false;
                if (line.StartsWith("#ifdef "))
                {
                    ifdefLength = 7;
                }
                else if (line.StartsWith("#ifndef "))
                {
                    ifdefLength = 8;
                    negativeIfDef = true;
                }
                else if (line.StartsWith("#if "))
                {
                    ifdefLength = 4;
                }

                if (ifdefLength > 0)
                {
                    string defineName = line.Substring(ifdefLength).Trim();
                    if (ifdefLength == 4 && defineName.StartsWith("defined(", StringComparison.Ordinal) &&
                        defineName[defineName.Length - 1] == ')')
                    {
                        defineName = defineName.Substring("defined(".Length, defineName.Length - "defined(".Length - 1).Trim();
                    }
                    if (!IsIdentifier(defineName))
                    {
                        _logError($"Unsupported preprocessor condition in '{_filePath}' at line {_lineNumber}: {line}");
                        return true;
                    }

                    _elseSections.Push(false);
                    if (_activeSections.Count > 0 && _activeSections.Peek() != true)
                    {
                        _activeSections.Push(null);
                    }
                    else
                    {
                        _activeSections.Push(_defineConstants.Contains(defineName) != negativeIfDef);
                    }

                    return true;
                }

                if (line == "#else")
                {
                    if (_activeSections.Count == 0 || _elseSections.Peek())
                    {
                        _logError($"Could not figure out ifdefs in '{_filePath}' around line {_lineNumber}.");
                    }
                    else
                    {
                        _elseSections.Pop();
                        _elseSections.Push(true);
                        bool? activeSection = _activeSections.Pop();
                        _activeSections.Push(activeSection.HasValue ? !activeSection.Value : (bool?)null);
                    }

                    return true;
                }

                if (line == "#endif")
                {
                    if (_activeSections.Count == 0)
                        _logError($"Could not figure out ifdefs in '{_filePath}' around line {_lineNumber}.");
                    else
                    {
                        _activeSections.Pop();
                        _elseSections.Pop();
                    }

                    return true;
                }

                if (line.StartsWith("#if") || line.StartsWith("#else") ||
                    line.StartsWith("#elif") || line.StartsWith("#endif"))
                {
                    _logError($"Unsupported preprocessor directive in '{_filePath}' at line {_lineNumber}: {line}");
                    return true;
                }

                return false;
            }

            internal void Complete()
            {
                if (_activeSections.Count != 0)
                    _logError($"Unterminated preprocessor condition in '{_filePath}' at line {_lineNumber}.");
            }

            internal bool IsActiveSection => _activeSections.Count == 0 || _activeSections.Peek() == true;

            static bool IsIdentifier(string text)
            {
                if (text.Length == 0)
                    return false;

                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (c != '_' && !(c >= 'A' && c <= 'Z') && !(c >= 'a' && c <= 'z') &&
                        !(i > 0 && c >= '0' && c <= '9'))
                        return false;
                }

                return true;
            }
        }
#nullable restore
    }
}
