// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Build.Framework;
using Microsoft.NET.Build.Tasks;
using Mono.Linker;
using Mono.Linker.Steps;

namespace ILLink.Tasks.Tests
{
    public class MockTask : ILLink
    {

        public List<(MessageImportance Importance, string Line)> Messages { get; } = new List<(MessageImportance Importance, string Line)>();
        public List<string> WorkingDirectories { get; } = new();
        public List<string> ResponseFiles { get; } = new();
        public string WorkingDirectory => GetWorkingDirectory() ?? Environment.CurrentDirectory;
        public (string WorkingDirectory, string CommandLine, string ResponseFile)? CacheInvocation { get; private set; }
        internal InvocationDescription CacheDescription { get; private set; }

        public string GetCommandLineCommands() => GenerateCommandLineCommands();
        public string GetResponseFileCommands() => GenerateResponseFileCommands();

        public bool TryGetCacheKey(string pathToTool, out string key)
        {
            // Match the normalization ToolTask.Execute applies before calling ExecuteTool.
            string commandLine = GenerateCommandLineCommands();
            commandLine = string.IsNullOrEmpty(commandLine) ? string.Empty : " " + commandLine;
            string responseFile = AdjustCommandsForOperatingSystem(GenerateResponseFileCommands());
            MethodInfo method = typeof(ILLink).GetMethod("DescribeInvocation", BindingFlags.Instance | BindingFlags.NonPublic);
            CacheDescription = (InvocationDescription)method.Invoke(this, new object[] { pathToTool, responseFile, commandLine });
            key = string.Empty;
            bool result = CacheDescription is not null && InvocationCache.TryComputeKey(Log, "ILLink", CacheDescription, out key);
            CacheInvocation = result
                ? (WorkingDirectory, AdjustCommandsForOperatingSystem(commandLine), responseFile) : null;
            return result;
        }

        protected override string GetWorkingDirectory()
        {
            string directory = base.GetWorkingDirectory();
            WorkingDirectories.Add(directory ?? Environment.CurrentDirectory);
            return directory;
        }

        protected override string GetResponseFileSwitch(string responseFilePath)
        {
            ResponseFiles.Add(File.ReadAllText(responseFilePath));
            return base.GetResponseFileSwitch(responseFilePath);
        }

        public MockTask()
        {
            // Ensure that [Required] members are non-null
            AssemblyPaths = Array.Empty<ITaskItem>();
            RootAssemblyNames = Array.Empty<ITaskItem>();
            ILLinkPath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "illink.dll");
        }

        public MockDriver CreateDriver()
        {
            using (var responseFileText = new StringReader(GenerateResponseFileCommands()))
            {
                var arguments = new Queue<string>();
                Driver.ParseResponseFile(responseFileText, arguments);
                return new MockDriver(arguments);
            }
        }

        public string GetToolPath() => GenerateFullPathToTool();

        public ProcessStartInfo GetStartInfo() => GetProcessStartInfo(GetToolPath(), "", "");

        public static string[] OptimizationNames
        {
            get
            {
                var fieldInfo = typeof(ILLink).GetField("_optimizationNames", BindingFlags.NonPublic | BindingFlags.Static);
                return (string[])fieldInfo.GetValue(null);
            }
        }

        public void SetOptimization(string optimization, bool enabled)
        {
            var property = typeof(ILLink).GetProperty(optimization);
            property.GetSetMethod().Invoke(this, new object[] { enabled });
        }

        static readonly string[] nonOptimizationBooleanProperties = new string[] {
            "DumpDependencies",
            "RemoveSymbols",
            "PreserveSymbolPaths",
            "TreatWarningsAsErrors",
            "SingleWarn"
        };

        public static IEnumerable<string> GetOptimizationPropertyNames()
        {
            foreach (var property in typeof(ILLink).GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.PropertyType != typeof(bool))
                    continue;
                if (nonOptimizationBooleanProperties.Contains(property.Name))
                    continue;
                yield return property.Name;
            }
        }

        protected override void LogEventsFromTextOutput(string singleLine, MessageImportance messageImportance) => Messages.Add((messageImportance, singleLine));
    }

    [MSBuildMultiThreadableTask]
    public class XmlBindingTask : ILLink
    {
        [Output]
        public string ResponseFile { get; set; }

        [Output]
        public string CommandLine { get; set; }

        [Output]
        public int TaskProcessId { get; set; }

        public override bool Execute()
        {
            ResponseFile = GenerateResponseFileCommands();
            CommandLine = GenerateCommandLineCommands();
            TaskProcessId = Environment.ProcessId;
            return true;
        }
    }

    public class MockBuildEngine : IBuildEngine
    {
        public List<BuildErrorEventArgs> Errors { get; } = new List<BuildErrorEventArgs>();
        public List<BuildWarningEventArgs> Warnings { get; } = new();
        public List<BuildMessageEventArgs> Messages { get; } = new();

        public void LogErrorEvent(BuildErrorEventArgs e) => Errors.Add(e);
        public void LogWarningEvent(BuildWarningEventArgs e) => Warnings.Add(e);
        public void LogMessageEvent(BuildMessageEventArgs e) => Messages.Add(e);
        public void LogCustomEvent(CustomBuildEventArgs e) { }
        public bool BuildProjectFile(string projectFileName, string[] targetNames, IDictionary globalProperties, IDictionary targetOutputs) => false;
        public bool ContinueOnError => false;
        public int LineNumberOfTaskNode => 0;
        public int ColumnNumberOfTaskNode => 0;
        public string ProjectFileOfTaskNode => null;
    }

    internal sealed class WarningPolicyBuildEngine : MockBuildEngine, IBuildEngine8
    {
        internal bool TreatWarningsAsErrors { get; set; }
        internal string WarningsAsErrors { get; set; }
        internal string WarningsNotAsErrors { get; set; }

        public bool ShouldTreatWarningAsError(string warningCode) =>
            warningCode != WarningsNotAsErrors && (TreatWarningsAsErrors || warningCode == WarningsAsErrors);

        public bool IsRunningMultipleNodes => false;
        public bool AllowFailureWithoutError { get; set; }
        public void Yield() { }
        public void Reacquire() { }
        public void LogTelemetry(string eventName, IDictionary<string, string> properties) { }
        public IReadOnlyDictionary<string, string> GetGlobalProperties() => new Dictionary<string, string>();
        public void RegisterTaskObject(object key, object obj, RegisteredTaskObjectLifetime lifetime, bool allowEarlyCollection) => throw new NotSupportedException();
        public object GetRegisteredTaskObject(object key, RegisteredTaskObjectLifetime lifetime) => throw new NotSupportedException();
        public object UnregisterTaskObject(object key, RegisteredTaskObjectLifetime lifetime) => throw new NotSupportedException();
        public bool BuildProjectFile(string projectFileName, string[] targetNames, IDictionary globalProperties, IDictionary targetOutputs, string toolsVersion) => throw new NotSupportedException();
        public bool BuildProjectFilesInParallel(string[] projectFileNames, string[] targetNames, IDictionary[] globalProperties, IDictionary[] targetOutputs, string[] toolsVersion, bool useResultsCache, bool unloadProjectsOnCompletion) => throw new NotSupportedException();
        public BuildEngineResult BuildProjectFilesInParallel(string[] projectFileNames, string[] targetNames, IDictionary[] globalProperties, IList<string>[] removeGlobalProperties, string[] toolsVersion, bool returnTargetOutputs) => throw new NotSupportedException();
    }

    public class MockDriver : Driver
    {
        public class CustomLogger : Mono.Linker.ILogger
        {
            public List<MessageContainer> Messages = new List<MessageContainer>();

            public void LogMessage(MessageContainer message)
            {
                Messages.Add(message);
            }
        }

        public MockDriver(Queue<string> arguments) : base(arguments)
        {
            // Always set up the context early on.
            Logger = new CustomLogger();
            SetupContext(Logger);
        }

        public new LinkContext Context => base.Context;

        public CustomLogger Logger { get; private set; }

        public IEnumerable<string> GetRootAssemblies()
        {
            foreach (var step in Context.Pipeline.GetSteps())
            {
                if (!(step is RootAssemblyInput))
                    continue;

                var assemblyName = (string)typeof(RootAssemblyInput).GetField("assemblyName", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(step);
                if (assemblyName == null)
                    continue;

                yield return assemblyName;
            }
        }

        public IEnumerable<string> GetRootDescriptors()
        {
            foreach (var step in Context.Pipeline.GetSteps())
            {
                if (!(step is ResolveFromXmlStep))
                    continue;

                var descriptor = (string)typeof(ResolveFromXmlStep).GetField("_xmlDocumentLocation", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(step);

                yield return descriptor;
            }
        }

        public IEnumerable<string> GetReferenceAssemblies()
        {
            return (IEnumerable<string>)typeof(AssemblyResolver).GetField("_references", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(Context.Resolver);
        }

        protected override void AddResolveFromXmlStep(Pipeline pipeline, string file)
        {
            // Don't try to load an xml file - just pretend it exists.
            pipeline.PrependStep(new ResolveFromXmlStep(documentStream: null, file));
        }

        protected override void AddXmlDependencyRecorder(LinkContext context, string file)
        {
            // Don't try to open the output file for writing - just pretend it exists.
            Context.Tracer.AddRecorder(MockXmlDependencyRecorder.Singleton);
        }

        protected override void AddDgmlDependencyRecorder(LinkContext context, string file)
        {
            // Don't try to open the output file for writing - just pretend it exists.
            Context.Tracer.AddRecorder(MockDgmlDependencyRecorder.Singleton);
        }

        public IEnumerable<IDependencyRecorder> GetDependencyRecorders()
        {
            return (IEnumerable<IDependencyRecorder>)typeof(Tracer).GetField("recorders", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(Context.Tracer);
        }

        public new bool GetOptimizationName(string optimization, out CodeOptimizations codeOptimizations)
        {
            return base.GetOptimizationName(optimization, out codeOptimizations);
        }

        public CodeOptimizations GetDefaultOptimizations()
        {
            return Context.Optimizations.Global;
        }

        public Dictionary<string, string> GetCustomData()
        {
            var field = typeof(LinkContext).GetField("_parameters", BindingFlags.NonPublic | BindingFlags.Instance);
            return (Dictionary<string, string>)field.GetValue(Context);
        }

        protected override List<BaseStep> CreateDefaultResolvers()
        {
            return new List<BaseStep>() {
                new RootAssemblyInput(null, AssemblyRootMode.EntryPoint)
            };
        }
    }

    public class MockXmlDependencyRecorder : IDependencyRecorder
    {
        public static MockXmlDependencyRecorder Singleton { get; } = new MockXmlDependencyRecorder();
        public void RecordDependency(object source, object arget, bool marked) { }
        public void RecordDependency(object target, in DependencyInfo reason, bool marked) { }
        public void FinishRecording() { }
    }

    public class MockDgmlDependencyRecorder : IDependencyRecorder
    {
        public static MockXmlDependencyRecorder Singleton { get; } = new MockXmlDependencyRecorder();
        public void RecordDependency(object source, object arget, bool marked) { }
        public void RecordDependency(object target, in DependencyInfo reason, bool marked) { }
        public void FinishRecording() { }
    }

    public class MockCustomStep : IStep
    {
        public void Process(LinkContext context) { }
    }

    public class MockCustomStep2 : MockCustomStep { }

    public class MockCustomStep3 : MockCustomStep { }

    public class MockCustomStep4 : MockCustomStep { }

    public class MockCustomStep5 : MockCustomStep { }

    public class MockCustomStep6 : MockCustomStep { }

    public class MockMarkHandler : IMarkHandler
    {
        public void Initialize(LinkContext context, MarkContext markContext) { }
    }

    public class MockMarkHandler2 : MockMarkHandler { }

    public class MockMarkHandler3 : MockMarkHandler { }

    public class MockMarkHandler4 : MockMarkHandler { }

}
