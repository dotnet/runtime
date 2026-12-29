// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Thunkerator
{
    public class InstructionSetGenerator
    {
        private sealed class InstructionSetInfo
        {
            public string Architecture { get; }
            public string ManagedName { get; }
            public string R2rName { get; }
            public string R2rNumericValue { get; }
            public string JitName { get; }
            public string CommandLineName { get; }

            public InstructionSetInfo(string architecture, string managedName, string r2rName, string r2rNumericValue, string jitName, string commandLineName)
            {
                Architecture = architecture;
                ManagedName = managedName;
                R2rName = string.IsNullOrEmpty(r2rName) ? managedName : r2rName;
                R2rNumericValue = r2rNumericValue;
                JitName = jitName;
                CommandLineName = commandLineName;
            }

            public InstructionSetInfo(string architecture, InstructionSetInfo similarInstructionSet)
            {
                Architecture = architecture;
                ManagedName = similarInstructionSet.ManagedName;
                R2rName = similarInstructionSet.R2rName;
                R2rNumericValue = similarInstructionSet.R2rNumericValue;
                JitName = similarInstructionSet.JitName;
                CommandLineName = similarInstructionSet.CommandLineName;
            }

            public string PublicName
            {
                get
                {
                    if (!string.IsNullOrEmpty(CommandLineName))
                        return CommandLineName;
                    if (!string.IsNullOrEmpty(ManagedName))
                        return ManagedName;
                    else if (!string.IsNullOrEmpty(R2rName))
                        return R2rName;
                    else
                        return JitName;
                }
            }
        }

        private sealed record InstructionSetGroup(string Names, string Archs, string Sets);

        private sealed class InstructionSetImplication
        {
            public string Architecture { get; }
            public string JitName { get; }
            public string ImpliedJitName { get; }

            public InstructionSetImplication(string architecture, string jitName, string impliedJitName)
            {
                Architecture = architecture;
                JitName = jitName;
                ImpliedJitName = impliedJitName;
            }

            public InstructionSetImplication(string architecture, InstructionSetImplication similarInstructionSet)
            {
                Architecture = architecture;
                ImpliedJitName = similarInstructionSet.ImpliedJitName;
                JitName = similarInstructionSet.JitName;
            }
        }

        private List<InstructionSetInfo> _instructionSets = new List<InstructionSetInfo>();
        private List<InstructionSetImplication> _implications = new List<InstructionSetImplication>();
        private List<InstructionSetGroup> _instructionSetsGroups = new List<InstructionSetGroup>();
        private Dictionary<string, HashSet<string>> _64bitVariants = new Dictionary<string, HashSet<string>>();
        private SortedDictionary<string, int> _r2rNamesByName = new SortedDictionary<string, int>();
        private SortedDictionary<int, string> _r2rNamesByNumber = new SortedDictionary<int, string>();
        private SortedSet<string> _architectures = new SortedSet<string>();
        private Dictionary<string, string> _architectureManagedNamespace = new Dictionary<string, string>();
        private Dictionary<string, HashSet<string>> _architectureJitNames = new Dictionary<string, HashSet<string>>();
        private Dictionary<string, HashSet<string>> _architectureVectorInstructionSetJitNames = new Dictionary<string, HashSet<string>>();
        private HashSet<string> _64BitArchitectures = new HashSet<string>();
        private Dictionary<string, string> _64BitVariantArchitectureJitNameSuffix = new Dictionary<string, string>();
        private Dictionary<string, string> _64BitVariantArchitectureManagedNameSuffix = new Dictionary<string, string>();

        // This represents the number of flags fields we currently track
        private const int FlagsFieldCount = 2;

        private void ArchitectureEncountered(string arch)
        {
            if (!_64bitVariants.ContainsKey(arch))
                _64bitVariants.Add(arch, new HashSet<string>());
            _architectures.Add(arch);
            if (!_architectureJitNames.ContainsKey(arch))
                _architectureJitNames.Add(arch, new HashSet<string>());
            if (!_architectureVectorInstructionSetJitNames.ContainsKey(arch))
                _architectureVectorInstructionSetJitNames.Add(arch, new HashSet<string>());
        }

        private void ValidateArchitectureEncountered(string arch)
        {
            if (!_architectures.Contains(arch))
                throw new Exception("Architecture not defined");
        }

        private static string ArchToIfDefArch(string arch)
        {
            if (arch == "X64")
                return "AMD64";
            if (arch == "RiscV64")
                return "RISCV64";
            if (arch is "Wasm32" or "Wasm64")
                return "WASMARCH";
            return arch;
        }

        // Architectures that share an ifdef (Wasm32 and Wasm64 under TARGET_WASMARCH) have identical native definitions, so the
        // native headers emit each ifdef block once.
        private IEnumerable<string> NativeArchitectures => _architectures.DistinctBy(ArchToIfDefArch);


        private string ArchToInstructionSetSuffixArch(string arch)
        {
            return _64BitVariantArchitectureJitNameSuffix[arch];
        }

        private string ArchToManagedInstructionSetSuffixArch(string arch)
        {
            return _64BitVariantArchitectureManagedNameSuffix[arch];
        }

        public bool ParseInput(TextReader tr)
        {
            int currentLineIndex = 1;
            for (string currentLine = tr.ReadLine(); currentLine != null; currentLine = tr.ReadLine(), currentLineIndex++)
            {
                try
                {
                    if (currentLine.Length == 0)
                    {
                        continue; // Its an empty line, ignore
                    }

                    if (currentLine[0] == ';')
                    {
                        continue; // Its a comment
                    }

                    string[] command = currentLine.Split(',');
                    for (int i = 0; i < command.Length; i++)
                    {
                        command[i] = command[i].Trim();
                    }
                    switch (command[0])
                    {
                        case "definearch":
                            if (command.Length != 6)
                                throw new Exception($"Incorrect number of args for definearch {command.Length}");
                            ArchitectureEncountered(command[1]);
                            if (command[2] == "64Bit")
                            {
                                _64BitArchitectures.Add(command[1]);
                            }
                            else if (command[2] != "32Bit")
                            {
                                throw new Exception("Architecture must be 32Bit or 64Bit");
                            }
                            _64BitVariantArchitectureJitNameSuffix[command[1]] = command[3];
                            _64BitVariantArchitectureManagedNameSuffix[command[1]] = command[4];
                            if (command[5] != "")
                            {
                                _architectureManagedNamespace[command[1]] = $"System.Runtime.Intrinsics.{command[5]}";
                            }
                            break;
                        case "instructionset":
                            if (command.Length != 7)
                                throw new Exception("Incorrect number of args for instructionset");
                            ValidateArchitectureEncountered(command[1]);
                            _architectureJitNames[command[1]].Add(command[5]);
                            _instructionSets.Add(new InstructionSetInfo(command[1], command[2], command[3], command[4], command[5], command[6]));
                            break;
                        case "vectorinstructionset":
                            if (command.Length != 3)
                                throw new Exception("Incorrect number of args for vectorinstructionset");
                            ValidateArchitectureEncountered(command[1]);
                            _architectureVectorInstructionSetJitNames[command[1]].Add(command[2]);
                            break;
                        case "instructionset64bit":
                            if (command.Length != 3)
                                throw new Exception("Incorrect number of args for instructionset");
                            ValidateArchitectureEncountered(command[1]);
                            _64bitVariants[command[1]].Add(command[2]);
                            _architectureJitNames[command[1]].Add(command[2] + "_" + ArchToInstructionSetSuffixArch(command[1]));
                            break;
                        case "implication":
                            if (command.Length != 4)
                                throw new Exception("Incorrect number of args for instructionset");
                            ValidateArchitectureEncountered(command[1]);
                            _implications.Add(new InstructionSetImplication(command[1], command[2], command[3]));
                            break;
                        case "instructionsetgroup":
                            if (command.Length != 4)
                                throw new Exception("Incorrect number of args for instructionsetgroup");
                            _instructionSetsGroups.Add(new InstructionSetGroup(command[1], command[2], command[3]));
                            break;
                        case "copyinstructionsets":
                            if (command.Length != 3)
                                throw new Exception("Incorrect number of args for instructionset");
                            ValidateArchitectureEncountered(command[1]);
                            ValidateArchitectureEncountered(command[2]);
                            string arch = command[1];
                            string targetarch = command[2];
                            foreach (var val in _instructionSets.ToArray())
                            {
                                if (val.Architecture != arch)
                                    continue;
                                _instructionSets.Add(new InstructionSetInfo(targetarch, val));
                                _architectureJitNames[targetarch].Add(val.JitName);
                            }
                            foreach (var val in _architectureVectorInstructionSetJitNames[arch].ToArray())
                            {
                                _architectureVectorInstructionSetJitNames[targetarch].Add(val);
                            }
                            foreach (var val in _implications.ToArray())
                            {
                                if (val.Architecture != arch)
                                    continue;
                                _implications.Add(new InstructionSetImplication(targetarch, val));
                            }
                            foreach (var val in _64bitVariants[arch])
                            {
                                _64bitVariants[targetarch].Add(val);
                                _architectureJitNames[targetarch].Add(val + "_" + ArchToInstructionSetSuffixArch(targetarch));
                            }
                            break;
                        default:
                            throw new Exception("Unknown command");
                    }
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine("Error parsing line {0} : {1}", currentLineIndex, e.Message);
                    return false;
                }
            }

            foreach (var instructionSet in _instructionSets)
            {
                if (!string.IsNullOrEmpty(instructionSet.R2rName))
                {
                    int r2rValue = int.Parse(instructionSet.R2rNumericValue);
                    if (_r2rNamesByName.ContainsKey(instructionSet.R2rName))
                    {
                        if (_r2rNamesByName[instructionSet.R2rName] != r2rValue)
                            throw new Exception("R2R name/number mismatch");
                    }
                    else
                    {
                        _r2rNamesByName.Add(instructionSet.R2rName, r2rValue);
                        _r2rNamesByNumber.Add(r2rValue, instructionSet.R2rName);
                    }
                }
            }

            foreach (var architectureInfo in _architectureJitNames)
            {
                if (architectureInfo.Value.Count > ((FlagsFieldCount * sizeof(ulong) * 8) - 2))
                {
                    throw new Exception("Too many instruction sets added. Update FlagsFieldCount");
                }
            }

            return true;
        }

        public void WriteManagedReadyToRunInstructionSet(TextWriter tr)
        {
            // Write header
            tr.Write(@"// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// DO NOT EDIT THIS FILE! IT IS AUTOGENERATED
// FROM /src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt
// using /src/coreclr/tools/Common/JitInterface/ThunkGenerator/gen.bat

using System;
using System.Runtime.InteropServices;

namespace Internal.ReadyToRunConstants
{
    public enum ReadyToRunInstructionSet
    {
");

            foreach (var r2rEntry in _r2rNamesByNumber)
            {
                tr.WriteLine($"        {r2rEntry.Value} = {r2rEntry.Key},");
            }
            tr.Write(@"    }
}
");
        }

        public void WriteManagedReadyToRunInstructionSetHelper(TextWriter tr)
        {
            // Write header
            tr.Write(@"// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// DO NOT EDIT THIS FILE! IT IS AUTOGENERATED
// FROM /src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt
// using /src/coreclr/tools/Common/JitInterface/ThunkGenerator/gen.bat

using System;
using System.Runtime.InteropServices;
using Internal.JitInterface;
using Internal.TypeSystem;

namespace Internal.ReadyToRunConstants
{
    public static class ReadyToRunInstructionSetHelper
    {
        public static ReadyToRunInstructionSet? R2RInstructionSet(this InstructionSet instructionSet, TargetArchitecture architecture)
        {
            switch (architecture)
            {");
            foreach (string architecture in _architectures)
            {
                tr.Write($@"
                case TargetArchitecture.{architecture}:
                {{
                    switch (instructionSet)
                    {{
");
                HashSet<string> handledJitNames = new HashSet<string>();

                foreach (var instructionSet in _instructionSets)
                {
                    if (instructionSet.Architecture != architecture) continue;
                    if (!handledJitNames.Add(instructionSet.JitName)) continue;

                    string r2rEnumerationValue;
                    if (!string.IsNullOrEmpty(instructionSet.R2rName))
                        r2rEnumerationValue = $"ReadyToRunInstructionSet.{instructionSet.R2rName}";
                    else
                        r2rEnumerationValue = $"null";

                    tr.WriteLine($"                        case InstructionSet.{architecture}_{instructionSet.JitName}: return {r2rEnumerationValue};");
                    if (_64bitVariants[architecture].Contains(instructionSet.JitName))
                    {
                        if (_64BitArchitectures.Contains(architecture))
                        {
                            tr.WriteLine($"                        case InstructionSet.{architecture}_{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)}: return {r2rEnumerationValue};");
                        }
                        else
                        {
                            tr.WriteLine($"                        case InstructionSet.{architecture}_{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)}: return null;");
                        }
                    }
                }

                tr.Write(@"
                        default: throw new Exception(""Unknown instruction set"");
                    }
                }
");
            }

            tr.Write(@"
                default: throw new Exception(""Unknown architecture"");
            }
        }
    }
}
");
        }

        public void WriteManagedJitInstructionSet(TextWriter tr)
        {
            // Write header
            tr.Write(@"// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// DO NOT EDIT THIS FILE! IT IS AUTOGENERATED
// FROM /src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt
// using /src/coreclr/tools/Common/JitInterface/ThunkGenerator/gen.bat

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Internal.TypeSystem;

namespace Internal.JitInterface
{
    public enum InstructionSet
    {
        ILLEGAL = 0,
");

            tr.WriteLine($"        NONE = {((FlagsFieldCount * sizeof(ulong) * 8) - 1)},");

            foreach (string architecture in _architectures)
            {
                foreach (var jitName in _architectureJitNames[architecture])
                {
                    tr.WriteLine($"        {architecture}_{jitName} = InstructionSet_{architecture}.{jitName},");
                }
            }

            tr.Write(@"    }
");

            foreach (string architecture in _architectures)
            {
                tr.WriteLine($"    public enum InstructionSet_{architecture}");
                tr.Write(@"    {
        ILLEGAL = InstructionSet.ILLEGAL,
        NONE = InstructionSet.NONE,
");

                int counter = 1;
                foreach (var jitName in _architectureJitNames[architecture])
                {
                    tr.WriteLine($"        {jitName} = {counter++},");
                }

                tr.Write(@"    }

");
            }

            tr.Write(@"    public unsafe struct InstructionSetFlags : IEnumerable<InstructionSet>
    {");
            tr.WriteLine();
            tr.WriteLine($"        private const int FlagsFieldCount = {FlagsFieldCount};");
            tr.WriteLine($"        private const int BitsPerFlagsField = 64;");
            tr.WriteLine($"        private fixed ulong _flags[FlagsFieldCount];");

            foreach (string architecture in _architectures)
            {
                tr.WriteLine($"        public IEnumerable<InstructionSet_{architecture}> {architecture}Flags => this.Select((x) => (InstructionSet_{architecture})x);");
                tr.WriteLine();
            }

            tr.Write(@"        public InstructionSetFlags() { }

        private static uint GetFlagsFieldIndex(InstructionSet instructionSet)
        {
            uint bitIndex = (uint)instructionSet;
            return (uint)(bitIndex / (uint)BitsPerFlagsField);
        }

        private static ulong GetRelativeBitMask(InstructionSet instructionSet)
        {
            return ((ulong)1) << ((int)instructionSet & 0x3F);
        }

        public void AddInstructionSet(InstructionSet instructionSet)
        {
            uint index = GetFlagsFieldIndex(instructionSet);
            _flags[index] |= GetRelativeBitMask(instructionSet);
        }

        public void RemoveInstructionSet(InstructionSet instructionSet)
        {
            uint index = GetFlagsFieldIndex(instructionSet);
            ulong bitIndex = GetRelativeBitMask(instructionSet);
            _flags[index] &= ~bitIndex;
        }

        public bool HasInstructionSet(InstructionSet instructionSet)
        {
            uint index = GetFlagsFieldIndex(instructionSet);
            ulong bitIndex = GetRelativeBitMask(instructionSet);
            return ((_flags[index] & bitIndex) != 0);
        }

        public bool Equals(InstructionSetFlags other)
        {
            for (int i = 0; i < FlagsFieldCount; i++)
            {
                if (_flags[i] != other._flags[i])
                {
                    return false;
                }
            }
            return true;
        }

        public void Add(InstructionSetFlags other)
        {
            for (int i = 0; i < FlagsFieldCount; i++)
            {
                _flags[i] |= other._flags[i];
            }
        }

        public void IntersectionWith(InstructionSetFlags other)
        {
            for (int i = 0; i < FlagsFieldCount; i++)
            {
                _flags[i] &= other._flags[i];
            }
        }

        public void Remove(InstructionSetFlags other)
        {
            for (int i = 0; i < FlagsFieldCount; i++)
            {
                _flags[i] &= ~other._flags[i];
            }
        }

        public bool IsEmpty()
        {
            for (int i = 0; i < FlagsFieldCount; i++)
            {
                if (_flags[i] != 0)
                {
                    return false;
                }
            }
            return true;
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        public IEnumerator<InstructionSet> GetEnumerator()
        {
            for (int i = 1; i < (int)InstructionSet.NONE; i++)
            {
                InstructionSet instructionSet = (InstructionSet)i;
                if (HasInstructionSet(instructionSet))
                {
                    yield return instructionSet;
                }
            }
        }

        public void ExpandInstructionSetByImplication(TargetArchitecture architecture)
        {
            this = ExpandInstructionSetByImplicationHelper(architecture, this);
        }

        public static InstructionSet ConvertToImpliedInstructionSetForVectorInstructionSets(TargetArchitecture architecture, InstructionSet input)
        {
            switch (architecture)
            {
");
            foreach (string architecture in _architectures)
            {
                if (_architectureVectorInstructionSetJitNames[architecture].Count == 0)
                    continue;

                tr.Write($@"                case TargetArchitecture.{architecture}:
                    switch (input)
                    {{
");
                foreach (var vectorInstructionSet in _architectureVectorInstructionSetJitNames[architecture])
                {
                    string impliedInstructionSet = null;
                    foreach (var implication in _implications)
                    {
                        if (implication.Architecture != architecture) continue;
                        if (implication.JitName == vectorInstructionSet)
                        {
                            if (impliedInstructionSet != null)
                            {
                                throw new Exception($"Vector instruction set {vectorInstructionSet} implies multiple instruction sets");
                            }
                            impliedInstructionSet = implication.ImpliedJitName;
                        }
                    }
                    if (impliedInstructionSet != null)
                    {
                        tr.WriteLine($"                        case InstructionSet.{architecture}_{vectorInstructionSet}: return InstructionSet.{architecture}_{impliedInstructionSet};");
                    }
                }
                tr.WriteLine(@"                    }
                    break;");
            }

            tr.Write(@"            }
            return input;
        }

        public static InstructionSetFlags ExpandInstructionSetByImplicationHelper(TargetArchitecture architecture, InstructionSetFlags input)
        {
            InstructionSetFlags oldflags;
            InstructionSetFlags resultflags = input;
            do
            {
                oldflags = resultflags;
                switch (architecture)
                {");
            foreach (string architecture in _architectures)
            {
                tr.Write($@"
                    case TargetArchitecture.{architecture}:
");
                HashSet<string> handledJitNames = new HashSet<string>();

                foreach (var instructionSet in _instructionSets)
                {
                    if (instructionSet.Architecture != architecture) continue;
                    if (_64BitArchitectures.Contains(architecture) && _64bitVariants[architecture].Contains(instructionSet.JitName))
                    {
                        if (!handledJitNames.Add(instructionSet.JitName)) continue;
                        AddImplication(architecture, instructionSet.JitName, $"{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)}");
                        AddImplication(architecture, $"{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)}", instructionSet.JitName);
                    }
                }
                foreach (var implication in _implications)
                {
                    if (implication.Architecture != architecture) continue;
                    AddImplication(architecture, implication.JitName, implication.ImpliedJitName);
                }
                tr.WriteLine("                        break;");
            }

            tr.Write(@"                }
            } while (!oldflags.Equals(resultflags));

            return resultflags;
        }

        // Expands unsupported instruction sets. If A implies B and B is unsupported, A is unsupported too.
        public void ExpandInstructionSetByReverseImplication(TargetArchitecture architecture)
        {
            this = ExpandInstructionSetByReverseImplicationHelper(architecture, this);
        }

        private static InstructionSetFlags ExpandInstructionSetByReverseImplicationHelper(TargetArchitecture architecture, InstructionSetFlags input)
        {
            InstructionSetFlags oldflags;
            InstructionSetFlags resultflags = input;
            do
            {
                oldflags = resultflags;
                switch (architecture)
                {
");
            foreach (string architecture in _architectures)
            {
                tr.Write($@"
                    case TargetArchitecture.{architecture}:
");
                HashSet<string> handledJitNames = new HashSet<string>();

                foreach (var instructionSet in _instructionSets)
                {
                    if (instructionSet.Architecture != architecture) continue;
                    if (_64BitArchitectures.Contains(architecture) && _64bitVariants[architecture].Contains(instructionSet.JitName))
                    {
                        if (!handledJitNames.Add(instructionSet.JitName)) continue;
                        AddReverseImplication(architecture, instructionSet.JitName, $"{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)}");
                    }
                }
                foreach (var implication in _implications)
                {
                    if (implication.Architecture != architecture) continue;
                    AddReverseImplication(architecture, implication.JitName, implication.ImpliedJitName);
                }
                tr.WriteLine("                        break;");
            }

            tr.Write(@"                }
            } while (!oldflags.Equals(resultflags));

            return resultflags;
        }

        private static Dictionary<(string, TargetArchitecture), string> AllInstructionSetGroups { get; } = new()
            {
");
            foreach (InstructionSetGroup group in _instructionSetsGroups)
            {
                foreach (string name in group.Names.Split(' '))
                {
                    foreach (string arch in group.Archs.Split(' '))
                    {
                        string key = $"\"{name}\",".PadRight(13, ' ') + $" TargetArchitecture.{arch}),".PadRight(27, ' ');
                        tr.WriteLine($"                {{ ({key} \"{group.Sets}\" }},");
                    }
                }
            }
            tr.Write(@"            };

        public static IEnumerable<string> AllCpuNames =>
            AllInstructionSetGroups.Keys.Select(key => key.Item1).Distinct();

        public static IEnumerable<string> CpuNameToInstructionSets(string cpu, TargetArchitecture arch) =>
            AllInstructionSetGroups.TryGetValue((cpu, arch), out string value) ? value.Split(' ') : null;

        public struct InstructionSetInfo
        {
            public readonly string Name;
            public readonly string ManagedName;
            public readonly InstructionSet InstructionSet;
            public readonly bool Specifiable;

            public InstructionSetInfo(string name, string managedName, InstructionSet instructionSet, bool specifiable)
            {
                Name = name;
                ManagedName = managedName;
                InstructionSet = instructionSet;
                Specifiable = specifiable;
            }
        }

        public static IEnumerable<InstructionSetInfo> ArchitectureToValidInstructionSets(TargetArchitecture architecture)
        {
            switch (architecture)
            {
");
            foreach (string architecture in _architectures)
            {
                tr.Write($@"
                case TargetArchitecture.{architecture}:
");
                foreach (var instructionSet in _instructionSets)
                {
                    if (instructionSet.Architecture != architecture) continue;
                    bool instructionSetIsSpecifiable = !string.IsNullOrEmpty(instructionSet.CommandLineName);
                    string name = instructionSet.PublicName;
                    string managedName = instructionSet.ManagedName;
                    string specifiable = instructionSetIsSpecifiable ? "true" : "false";
                    string instructionSetString = $"InstructionSet.{architecture}_{instructionSet.JitName}";
                    tr.WriteLine($"                    yield return new InstructionSetInfo(\"{name}\", \"{managedName}\", {instructionSetString}, {specifiable});");
                }
                tr.WriteLine("                    break;");
            }

            tr.Write(@"            }
        }

        public void Set64BitInstructionSetVariants(TargetArchitecture architecture)
        {
            switch (architecture)
            {
");
            foreach (string architecture in _architectures)
            {
                tr.Write($@"
                case TargetArchitecture.{architecture}:
");
                HashSet<string> handledJitNames = new HashSet<string>();

                foreach (var instructionSet in _instructionSets)
                {
                    if (instructionSet.Architecture != architecture) continue;
                    if (_64BitArchitectures.Contains(architecture) && _64bitVariants[architecture].Contains(instructionSet.JitName))
                    {
                        if (!handledJitNames.Add(instructionSet.JitName)) continue;
                        tr.WriteLine($"                    if (HasInstructionSet(InstructionSet.{architecture}_{instructionSet.JitName}))");
                        tr.WriteLine($"                        AddInstructionSet(InstructionSet.{architecture}_{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)});");
                    }
                }

                tr.WriteLine("                    break;");
            }
            tr.Write(@"            }
        }

        public void Set64BitInstructionSetVariantsUnconditionally(TargetArchitecture architecture)
        {
            switch (architecture)
            {
");
            foreach (string architecture in _architectures)
            {
                tr.Write($@"
                case TargetArchitecture.{architecture}:
");
                HashSet<string> handledJitNames = new HashSet<string>();

                foreach (var instructionSet in _instructionSets)
                {
                    if (instructionSet.Architecture != architecture) continue;
                    if (_64bitVariants[architecture].Contains(instructionSet.JitName))
                    {
                        if (!handledJitNames.Add(instructionSet.JitName)) continue;
                        tr.WriteLine($"                    AddInstructionSet(InstructionSet.{architecture}_{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)});");
                    }
                }

                tr.WriteLine("                    break;");
            }
            tr.Write(@"            }
        }
    }
}
");
            return;

            void AddReverseImplication(string architecture, string jitName, string impliedJitName)
            {
                AddImplication(architecture, impliedJitName, jitName);
            }

            void AddImplication(string architecture, string jitName, string impliedJitName)
            {
                tr.WriteLine($"                        if (resultflags.HasInstructionSet(InstructionSet.{architecture}_{jitName}))");
                tr.WriteLine($"                            resultflags.AddInstructionSet(InstructionSet.{architecture}_{impliedJitName});");
            }
        }

        // The parts of the instruction set support that need the type system.
        public void WriteManagedJitInstructionSetParser(TextWriter tr)
        {
            tr.Write(@"// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// DO NOT EDIT THIS FILE! IT IS AUTOGENERATED
// FROM /src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt
// using /src/coreclr/tools/Common/JitInterface/ThunkGenerator/gen.bat

using System.Collections.Generic;
using Internal.TypeSystem;

namespace Internal.JitInterface
{
    public static class InstructionSetParser
    {
        public static InstructionSet LookupPlatformIntrinsicInstructionSet(TargetArchitecture targetArch, TypeDesc intrinsicType)
        {
            MetadataType metadataType = intrinsicType.GetTypeDefinition() as MetadataType;
            if (metadataType == null)
                return InstructionSet.ILLEGAL;

            string namespaceName = metadataType.GetNamespace();
            string typeName = metadataType.GetName();
            string nestedTypeName = null;
            while (metadataType.ContainingType != null)
            {
                var enclosingType = metadataType.ContainingType;
                namespaceName = enclosingType.GetNamespace();
                nestedTypeName = nestedTypeName is null ? metadataType.GetName() : $""{metadataType.GetName()}_{nestedTypeName}"";
                typeName = enclosingType.GetName();
                metadataType = enclosingType;
            }

            string platformIntrinsicNamespace;

            switch (targetArch)
            {");

            foreach (string architecture in _architectures)
            {
                if (!_architectureManagedNamespace.ContainsKey(architecture))
                    continue;

                string ns = _architectureManagedNamespace[architecture];
                tr.Write($@"
                case TargetArchitecture.{architecture}:
                    platformIntrinsicNamespace = ""{ns}"";
                    break;
");
            }

            tr.Write(@"
                default:
                    return InstructionSet.ILLEGAL;
            }
");
            tr.Write(@"
            if (namespaceName != platformIntrinsicNamespace)
                return InstructionSet.ILLEGAL;

            switch (targetArch)
            {
");
            foreach (string architecture in _architectures)
            {
                tr.Write($@"
                case TargetArchitecture.{architecture}:
                    switch (typeName)
                    {{");

                var archInstructionSets = _instructionSets.Where(isa => isa.Architecture == architecture && !string.IsNullOrEmpty(isa.ManagedName)).ToArray();
                foreach (var instructionSet in archInstructionSets)
                {
                    // Nested instructionSets are handled as part of their parent instruction set.
                    // It's unlikely we'll ever have an implementing managed class with an underscore
                    // in the public name, so we assume the underscore is a nested type name separator.
                    if (instructionSet.ManagedName.Contains('_'))
                        continue;

                    List<InstructionSetInfo> relatedInstructionSets = [instructionSet];
                    foreach (var potentialNestedInstructionSet in archInstructionSets)
                    {
                        string managedName = potentialNestedInstructionSet.ManagedName;
                        if (managedName.Contains('_') && instructionSet.ManagedName == managedName[..managedName.IndexOf('_')])
                        {
                            relatedInstructionSets.Add(potentialNestedInstructionSet);
                        }
                    }

                    tr.Write(@$"
                        case ""{instructionSet.ManagedName}"":");

                    string indent = "";
                    foreach (var relatedInstructionSet in relatedInstructionSets)
                    {
                        string nestedTypeName = relatedInstructionSet == instructionSet ? null : relatedInstructionSet.ManagedName[(relatedInstructionSet.ManagedName.IndexOf('_') + 1)..];
                        bool hasSixtyFourBitInstructionSet = _64bitVariants[architecture].Contains(relatedInstructionSet.JitName) && _64BitArchitectures.Contains(architecture);
                        if (hasSixtyFourBitInstructionSet)
                        {
                            string sixtyFourBitInstructionSet = ArchToManagedInstructionSetSuffixArch(architecture);
                            tr.Write($@"
                            {indent}if (nestedTypeName == ""{(nestedTypeName is null ? sixtyFourBitInstructionSet : $"{nestedTypeName}_{sixtyFourBitInstructionSet}")}"")
                                {indent}return InstructionSet.{architecture}_{relatedInstructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)};
                            {indent}else");

                            indent += "    ";
                        }
                        if (nestedTypeName != null)
                        {
                            tr.Write($@"
                            {indent}if (nestedTypeName == ""{nestedTypeName}"")
                                {indent}return InstructionSet.{architecture}_{relatedInstructionSet.JitName};
                            {indent}else");

                            indent += "    ";
                        }
                    }

                    tr.Write($@"
                            {indent}return InstructionSet.{architecture}_{instructionSet.JitName};
");
                }
                tr.Write($@"
                        default:
                            return InstructionSet.ILLEGAL;
                    }}");
            }

            tr.Write(@"
            }
            return InstructionSet.ILLEGAL;
        }

        public static IEnumerable<MetadataType> LookupPlatformIntrinsicTypes(TypeSystemContext context, InstructionSet instructionSet)
        {
            switch ((instructionSet, context.Target.Architecture))
            {");

            foreach (string architecture in _architectures.Where(_architectureManagedNamespace.ContainsKey))
            {
                var ns = _architectureManagedNamespace[architecture];
                var archInstructionSets = _instructionSets.Where(isa => isa.Architecture == architecture && !string.IsNullOrEmpty(isa.ManagedName)).GroupBy(isa => isa.JitName).ToArray();
                foreach (var instructionSets in archInstructionSets)
                {
                    string jitName = instructionSets.Key;
                    tr.Write($@"
                case (InstructionSet.{architecture}_{jitName}, TargetArchitecture.{architecture}):");

                    bool hasSixtyFourBitInstructionSet = _64bitVariants[architecture].Contains(jitName) && _64BitArchitectures.Contains(architecture);
                    if (hasSixtyFourBitInstructionSet)
                    {
                        tr.Write($@"
                case (InstructionSet.{architecture}_{jitName}_{ArchToInstructionSetSuffixArch(architecture)}, TargetArchitecture.{architecture}):");
                    }

                    foreach (var instructionSet in instructionSets)
                    {
                        string managedName = instructionSet.ManagedName;
                        if (managedName.Contains('_'))
                        {
                            // This is a nested type
                            string parentName = managedName[..managedName.IndexOf('_')];
                            string nestedName = managedName[(managedName.IndexOf('_') + 1)..];
                            tr.Write($@"
                {{
                    var parentType = context.SystemModule.GetType(""{ns}""u8, ""{parentName}""u8, false);
                    if (parentType != null)
                    {{
                        yield return parentType;
                        var nestedType = parentType.GetNestedType(""{nestedName}""u8);
                        if (nestedType != null)
                        {{
                            yield return nestedType;");

                            if (hasSixtyFourBitInstructionSet)
                            {
                                string sixtyFourBitSuffix = ArchToManagedInstructionSetSuffixArch(architecture);
                                tr.Write($@"
                            if (instructionSet == InstructionSet.{architecture}_{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)})
                            {{
                                var nestedType64 = parentType.GetNestedType(""{nestedName}_{sixtyFourBitSuffix}""u8);
                                if (nestedType64 != null)
                                {{
                                    yield return nestedType64;
                                }}
                            }}");
                            }

                            tr.Write($@"
                        }}
                    }}
                }}");
                        }
                        else
                        {
                            tr.Write($@"
                {{
                    var type = context.SystemModule.GetType(""{ns}""u8, ""{managedName}""u8, false);
                    if (type != null)
                    {{
                        yield return type;");

                            if (hasSixtyFourBitInstructionSet)
                            {
                                string sixtyFourBitSuffix = ArchToManagedInstructionSetSuffixArch(architecture);
                                tr.Write($@"
                        if (instructionSet == InstructionSet.{architecture}_{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)})
                        {{
                            var nestedType = type.GetNestedType(""{sixtyFourBitSuffix}""u8);
                            if (nestedType != null)
                            {{
                                yield return nestedType;
                            }}
                        }}");
                            }

                            tr.Write($@"
                    }}
                }}");
                        }
                    }

                    tr.Write($@"
                break;
");
                }
            }

            tr.Write(@"
            }
        }
    }
}
");
        }

        public void WriteNativeCorInfoInstructionSet(TextWriter tr)
        {
            // Write header
            tr.Write(@"// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// DO NOT EDIT THIS FILE! IT IS AUTOGENERATED
// FROM /src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt
// using /src/coreclr/tools/Common/JitInterface/ThunkGenerator/gen.bat

#ifndef CORINFOINSTRUCTIONSET_H
#define CORINFOINSTRUCTIONSET_H

#include ""readytoruninstructionset.h""
#include <stdint.h>

enum CORINFO_InstructionSet
{
    InstructionSet_ILLEGAL = 0,
");

            int lastAvailableBit = (FlagsFieldCount * 64) - 2;
            tr.WriteLine($"    InstructionSet_Vector = {lastAvailableBit},");
            tr.WriteLine($"    InstructionSet_NONE = {lastAvailableBit + 1},");

            foreach (string architecture in NativeArchitectures)
            {
                tr.WriteLine($"#ifdef TARGET_{ArchToIfDefArch(architecture)}");
                int counter = 1;
                foreach (var jitName in _architectureJitNames[architecture])
                {
                    tr.WriteLine($"    InstructionSet_{jitName}={counter++},");
                }
                tr.WriteLine($"#endif // TARGET_{ArchToIfDefArch(architecture)}");
            }
            tr.Write(@"
};

struct CORINFO_InstructionSetFlags
{
private:
");

            tr.WriteLine($"    static const int32_t FlagsFieldCount = {FlagsFieldCount};");
            tr.WriteLine($"    static const int32_t BitsPerFlagsField = sizeof(uint64_t) * 8;");
            tr.WriteLine($"    uint64_t _flags[FlagsFieldCount] = {{ }};");

            tr.Write(@"

    static uint32_t GetFlagsFieldIndex(CORINFO_InstructionSet instructionSet)
    {
        uint32_t bitIndex = (uint32_t)instructionSet;
        return (uint32_t)(bitIndex / (uint32_t)BitsPerFlagsField);
    }

    static uint64_t GetRelativeBitMask(CORINFO_InstructionSet instructionSet)
    {
        return ((uint64_t)1) << (instructionSet & 0x3F);
    }

public:

    const int GetInstructionFlagsFieldCount() const
    {
        return FlagsFieldCount;
    }

    void AddInstructionSet(CORINFO_InstructionSet instructionSet)
    {
        uint32_t index = GetFlagsFieldIndex(instructionSet);
        _flags[index] |= GetRelativeBitMask(instructionSet);
    }

    void RemoveInstructionSet(CORINFO_InstructionSet instructionSet)
    {
        uint32_t index = GetFlagsFieldIndex(instructionSet);
        uint64_t bitIndex = GetRelativeBitMask(instructionSet);
        _flags[index] &= ~bitIndex;
    }

    bool HasInstructionSet(CORINFO_InstructionSet instructionSet) const
    {
        uint32_t index = GetFlagsFieldIndex(instructionSet);
        uint64_t bitIndex = GetRelativeBitMask(instructionSet);
        return ((_flags[index] & bitIndex) != 0);
    }

    bool Equals(CORINFO_InstructionSetFlags other) const
    {
        for (int i = 0; i < FlagsFieldCount; i++)
        {
            if (_flags[i] != other._flags[i])
            {
                return false;
            }

        }
        return true;
    }

    void Add(CORINFO_InstructionSetFlags other)
    {
        for (int i = 0; i < FlagsFieldCount; i++)
        {
            _flags[i] |= other._flags[i];
        }
    }

    bool IsEmpty() const
    {
        for (int i = 0; i < FlagsFieldCount; i++)
        {
            if (_flags[i] != 0)
            {
                return false;
            }

        }
        return true;
    }

    void Reset()
    {
        for (int i = 0; i < FlagsFieldCount; i++)
        {
            _flags[i] = 0;
        }
    }

    void Set64BitInstructionSetVariants()
    {
");
            foreach (string architecture in NativeArchitectures)
            {
                tr.WriteLine($"#ifdef TARGET_{ArchToIfDefArch(architecture)}");
                HashSet<string> handledJitNames = new HashSet<string>();

                foreach (var instructionSet in _instructionSets)
                {
                    if (instructionSet.Architecture != architecture) continue;
                    if (_64BitArchitectures.Contains(architecture) && _64bitVariants[architecture].Contains(instructionSet.JitName))
                    {
                        if (!handledJitNames.Add(instructionSet.JitName)) continue;
                        tr.WriteLine($"        if (HasInstructionSet(InstructionSet_{instructionSet.JitName}))");
                        tr.WriteLine($"            AddInstructionSet(InstructionSet_{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)});");
                    }
                }

                tr.WriteLine($"#endif // TARGET_{ArchToIfDefArch(architecture)}");
            }
            tr.Write(@"
    }

    uint64_t* GetFlagsRaw()
    {
        return _flags;
    }
};

inline CORINFO_InstructionSetFlags EnsureInstructionSetFlagsAreValid(CORINFO_InstructionSetFlags input)
{
    CORINFO_InstructionSetFlags oldflags = input;
    CORINFO_InstructionSetFlags resultflags = input;
    do
    {
        oldflags = resultflags;
");
            foreach (string architecture in NativeArchitectures)
            {
                tr.WriteLine($"#ifdef TARGET_{ArchToIfDefArch(architecture)}");
                HashSet<string> handledJitNames = new HashSet<string>();

                foreach (var instructionSet in _instructionSets)
                {
                    if (instructionSet.Architecture != architecture) continue;
                    if (_64BitArchitectures.Contains(architecture) && _64bitVariants[architecture].Contains(instructionSet.JitName))
                    {
                        if (!handledJitNames.Add(instructionSet.JitName)) continue;
                        AddImplication(architecture, instructionSet.JitName, $"{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)}");
                        AddImplication(architecture, $"{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)}", instructionSet.JitName);
                    }
                }
                foreach (var implication in _implications)
                {
                    if (implication.Architecture != architecture) continue;
                    AddImplication(architecture, implication.JitName, implication.ImpliedJitName);
                }
                tr.WriteLine($"#endif // TARGET_{ArchToIfDefArch(architecture)}");
            }
            tr.Write(@"
    } while (!oldflags.Equals(resultflags));
    return resultflags;
}

inline const char *InstructionSetToString(CORINFO_InstructionSet instructionSet)
{
#ifdef _MSC_VER
#pragma warning(push)
#pragma warning(disable: 4065) // disable warning for switch statement with only default label.
#endif

    switch (instructionSet)
    {
");
            foreach (string architecture in NativeArchitectures)
            {
                tr.WriteLine($"#ifdef TARGET_{ArchToIfDefArch(architecture)}");
                HashSet<string> handledJitNames = new HashSet<string>();

                foreach (var instructionSet in _instructionSets)
                {
                    if (instructionSet.Architecture != architecture) continue;
                    if (!handledJitNames.Add(instructionSet.JitName)) continue;
                    tr.WriteLine($"        case InstructionSet_{instructionSet.JitName} :");
                    tr.WriteLine($"            return \"{instructionSet.JitName}\";");
                    if (_64BitArchitectures.Contains(architecture) && _64bitVariants[architecture].Contains(instructionSet.JitName))
                    {
                        tr.WriteLine($"        case InstructionSet_{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)} :");
                        tr.WriteLine($"            return \"{instructionSet.JitName}_{ArchToInstructionSetSuffixArch(architecture)}\";");
                    }
                }
                tr.WriteLine($"#endif // TARGET_{ArchToIfDefArch(architecture)}");
            }
            tr.Write(@"
        default:
            return ""UnknownInstructionSet"";
    }
#ifdef _MSC_VER
#pragma warning(pop)
#endif
}

inline CORINFO_InstructionSet InstructionSetFromR2RInstructionSet(ReadyToRunInstructionSet r2rSet)
{
#ifdef _MSC_VER
#pragma warning(push)
#pragma warning(disable: 4065) // disable warning for switch statement with only default label.
#endif

    switch (r2rSet)
    {
");
            foreach (string architecture in NativeArchitectures)
            {
                tr.WriteLine($"#ifdef TARGET_{ArchToIfDefArch(architecture)}");
                HashSet<string> handledR2rNames = new HashSet<string>();

                foreach (var instructionSet in _instructionSets)
                {
                    if (instructionSet.Architecture != architecture) continue;
                    if (string.IsNullOrEmpty(instructionSet.R2rName)) continue;
                    if (!handledR2rNames.Add(instructionSet.R2rName)) continue;
                    string r2rEnumerationValue = $"READYTORUN_INSTRUCTION_{instructionSet.R2rName}";
                    tr.WriteLine($"        case {r2rEnumerationValue}: return InstructionSet_{instructionSet.JitName};");
                }
                tr.WriteLine($"#endif // TARGET_{ArchToIfDefArch(architecture)}");
            }
            tr.Write(@"
        default:
            return InstructionSet_ILLEGAL;
    }
#ifdef _MSC_VER
#pragma warning(pop)
#endif
}

#endif // CORINFOINSTRUCTIONSET_H
");
            return;

            void AddImplication(string architecture, string jitName, string impliedJitName)
            {
                tr.WriteLine($"        if (resultflags.HasInstructionSet(InstructionSet_{jitName}) && !resultflags.HasInstructionSet(InstructionSet_{impliedJitName}))");
                tr.WriteLine($"            resultflags.RemoveInstructionSet(InstructionSet_{jitName});");
            }
        }

        public void WriteNativeReadyToRunInstructionSet(TextWriter tr)
        {
            // Write header
            tr.Write(@"// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// DO NOT EDIT THIS FILE! IT IS AUTOGENERATED
// FROM /src/coreclr/tools/Common/JitInterface/ThunkGenerator/InstructionSetDesc.txt
// using /src/coreclr/tools/Common/JitInterface/ThunkGenerator/gen.bat

#ifndef READYTORUNINSTRUCTIONSET_H
#define READYTORUNINSTRUCTIONSET_H
enum ReadyToRunInstructionSet
{
");

            foreach (var r2rEntry in _r2rNamesByNumber)
            {
                tr.WriteLine($"    READYTORUN_INSTRUCTION_{r2rEntry.Value}={r2rEntry.Key},");
            }
            tr.Write(@"
};

#endif // READYTORUNINSTRUCTIONSET_H
");
        }
    }
}
