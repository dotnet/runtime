// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Build.Construction;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Execution;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.NET.Build.Tasks;
using Mono.Linker;
using Xunit;
using Task = System.Threading.Tasks.Task;

namespace ILLink.Tasks.Tests
{
    [CollectionDefinition(nameof(TaskArgumentTests), DisableParallelization = true)]
    public class TaskArgumentTestsCollection { }

    // These tests ensure that the task options correctly flow from
    // the task -> response file -> parsed arguments -> options on LinkContext
    [Collection(nameof(TaskArgumentTests))]
    public class TaskArgumentTests
    {
        [Fact]
        public void TaskDeclaresMultithreadedSupport()
        {
            Assert.NotNull(typeof(ILLink).GetCustomAttribute<MSBuildMultiThreadableTaskAttribute>(inherit: false));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task TaskEnvironmentsAreIsolated(bool relativeHostPath)
        {
            string processDirectory = Environment.CurrentDirectory;
            string processHost = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            await Task.WhenAll(Enumerable.Range(0, 2).Select(index => Task.Run(() =>
            {
                string projectDirectory = Path.Combine(processDirectory, $"project{index}");
                string hostPath = Path.Combine(projectDirectory, "dotnet");
                var task = new MockTask
                {
                    TaskEnvironment = TaskEnvironment.CreateWithProjectDirectoryAndEnvironment(
                        projectDirectory, new Dictionary<string, string>
                        {
                            { "DOTNET_HOST_PATH", relativeHostPath ? "dotnet" : hostPath },
                            { "ILLINK_TEST_ENVIRONMENT", index.ToString() }
                        }),
                    BuildEngine = new MockBuildEngine(),
                    AssemblyPaths = new ITaskItem[] { new TaskItem("Assembly.dll") },
                    ReferenceAssemblyPaths = new ITaskItem[] { new TaskItem("Reference.dll") },
                    OutputDirectory = new TaskItem("linked")
                };

                Assert.Equal(hostPath, task.GetToolPath());
                var startInfo = task.GetStartInfo();
                Assert.Equal(projectDirectory, startInfo.WorkingDirectory);
                Assert.Equal(relativeHostPath ? "dotnet" : hostPath, startInfo.Environment["DOTNET_HOST_PATH"]);
                Assert.Equal(index.ToString(), startInfo.Environment["ILLINK_TEST_ENVIRONMENT"]);
                using var driver = task.CreateDriver();
                // Relative arguments are passed through and resolved by the tool's working directory.
                Assert.Equal(new[] { "Assembly.dll", "Reference.dll" }, driver.GetReferenceAssemblies());
                Assert.Equal("linked", driver.Context.OutputDirectory);
            })));
            Assert.Equal(processDirectory, Environment.CurrentDirectory);
            Assert.Equal(processHost, Environment.GetEnvironmentVariable("DOTNET_HOST_PATH"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void MissingTaskLocalHostPath(string hostPath)
        {
            var task = new MockTask
            {
                TaskEnvironment = TaskEnvironment.CreateWithProjectDirectoryAndEnvironment(
                    Environment.CurrentDirectory, new Dictionary<string, string>())
            };
            task.TaskEnvironment.SetEnvironmentVariable("DOTNET_HOST_PATH", hostPath);
            Assert.Equal("DOTNET_HOST_PATH is not set", Assert.Throws<InvalidOperationException>(() => task.GetToolPath()).Message);
        }

        [Theory]
        [InlineData(false, null, false)]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, null, false)]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        public void XmlPathParameters(bool multiThreaded, bool? optionalInputs, bool absolutePaths)
        {
            string projectDirectory = Directory.CreateTempSubdirectory().FullName;
            try
            {
                string assemblyPath = Path.Combine("input with spaces;percent%", "Assembly.dll");
                string referencePath = Path.Combine("ref", "Reference.dll");
                string descriptorPath = Path.Combine("descriptors", "root.xml");
                string stepPath = Path.Combine("steps", "custom.dll");
                string linkerPath = Path.Combine("tools", "illink.dll");
                string outputPath = "output with spaces";
                var taskElement = new XElement(nameof(XmlBindingTask),
                    new XAttribute("AssemblyPaths", "@(Assembly)"),
                    new XAttribute("RootAssemblyNames", "Assembly"),
                    new XAttribute("OutputDirectory", InputPath(outputPath)),
                    new XElement("Output", new XAttribute("TaskParameter", nameof(XmlBindingTask.ResponseFile)), new XAttribute("PropertyName", "ResponseFile")),
                    new XElement("Output", new XAttribute("TaskParameter", nameof(XmlBindingTask.CommandLine)), new XAttribute("PropertyName", "CommandLine")),
                    new XElement("Output", new XAttribute("TaskParameter", nameof(XmlBindingTask.TaskProcessId)), new XAttribute("PropertyName", "TaskProcessId")));
                if (optionalInputs is bool includeInputs)
                {
                    taskElement.Add(
                        new XAttribute("ReferenceAssemblyPaths", includeInputs ? InputPath(referencePath) : ""),
                        new XAttribute("RootDescriptorFiles", includeInputs ? "@(Descriptor)" : ""),
                        new XAttribute("CustomSteps", includeInputs ? "@(Step)" : ""),
                        new XAttribute("ILLinkPath", includeInputs ? InputPath(linkerPath) : ""));
                }
                var xml = new XElement("Project",
                    new XElement("UsingTask",
                        new XAttribute("TaskName", nameof(XmlBindingTask)),
                        new XAttribute("AssemblyFile", typeof(XmlBindingTask).Assembly.Location)),
                    new XElement("ItemGroup",
                        new XElement("Assembly", new XAttribute("Include", InputPath(assemblyPath)),
                            new XElement("TrimMode", "copy"), new XElement("TrimmerSingleWarn", "false")),
                        new XElement("Descriptor", new XAttribute("Include", InputPath(descriptorPath))),
                        new XElement("Step", new XAttribute("Include", InputPath(stepPath)),
                            new XElement("Type", "Custom.Step"), new XElement("BeforeStep", "MarkStep"))),
                    new XElement("Target", new XAttribute("Name", "Run"), taskElement));
                using var collection = new ProjectCollection();
                using XmlReader reader = xml.CreateReader();
                var root = ProjectRootElement.Create(reader, collection);
                root.FullPath = Path.Combine(projectDirectory, "test.proj");
                var project = new ProjectInstance(root, null, null, collection);
                using var manager = new BuildManager();
                var parameters = new BuildParameters(collection)
                {
                    EnableNodeReuse = false,
                    MaxNodeCount = 1,
                    MultiThreaded = multiThreaded
                };
                BuildResult result = manager.Build(parameters,
                    new BuildRequestData(project, new[] { "Run" }, null, BuildRequestDataFlags.ProvideProjectStateAfterBuild));
                Assert.Equal(BuildResultCode.Success, result.OverallResult);
                Assert.Equal(Environment.ProcessId.ToString(), result.ProjectStateAfterBuild.GetPropertyValue("TaskProcessId"));
                string response = result.ProjectStateAfterBuild.GetPropertyValue("ResponseFile");
                Assert.Contains($"-reference \"{ExpectedPath(assemblyPath)}\"", response);
                Assert.Contains("--action copy \"Assembly\"", response);
                Assert.Contains("--singlewarn- \"Assembly\"", response);
                Assert.Contains("-a \"Assembly\"", response);
                Assert.Contains($"-out \"{ExpectedPath(outputPath)}\"", response);
                string command = result.ProjectStateAfterBuild.GetPropertyValue("CommandLine");
                if (optionalInputs == true)
                {
                    Assert.Contains($"-reference \"{ExpectedPath(referencePath)}\"", response);
                    Assert.Contains($"-x \"{ExpectedPath(descriptorPath)}\"", response);
                    Assert.Contains($"--custom-step \"-MarkStep:Custom.Step,{ExpectedPath(stepPath)}\"", response);
                    Assert.Equal($"\"{ExpectedPath(linkerPath)}\"", command);
                }
                else
                {
                    Assert.DoesNotContain("-x ", response);
                    Assert.DoesNotContain("--custom-step ", response);
                    Assert.DoesNotContain("Reference.dll", response);
                    string taskDirectory = Path.GetDirectoryName(typeof(ILLink).Assembly.Location);
                    string defaultLinkerPath = Path.Combine(Path.GetDirectoryName(taskDirectory), "net", "illink.dll");
                    Assert.Equal($"\"{defaultLinkerPath}\"", command);
                }

                string ExpectedPath(string path) => absolutePaths ? Path.Combine(projectDirectory, path) : path;
                string InputPath(string path) => ProjectCollection.Escape(ExpectedPath(path));
            }
            finally
            {
                Directory.Delete(projectDirectory, recursive: true);
            }
        }

        public static IEnumerable<object[]> AssemblyPathsCases => new List<object[]> {
            new object [] {
                new ITaskItem [] {
                    new TaskItem("Assembly.dll", new Dictionary<string, string> { { "trimmode", "copy" } })
                }
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem("Assembly.dll", new Dictionary<string, string> { { "TrimMode", "Copy" } })
                }
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem("path with/spaces/Assembly.dll")
                }
            },
            new object [] {
                new ITaskItem [] {
                    // same path
                    new TaskItem("path/to/Assembly1.dll"),
                    new TaskItem("path/to/Assembly2.dll")
                }
            },
            new object [] {
                new ITaskItem [] {
                    // same assembly
                    new TaskItem("path/to/Assembly.dll"),
                    new TaskItem("path/to/Assembly.dll")
                }
            },
            new object [] {
                new ITaskItem [] {
                    // same assembly name, different paths
                    new TaskItem("path1/Assembly.dll"),
                    new TaskItem("path2/Assembly.dll")
                }
            }
        };

        [Theory]
        [InlineData("full", AssemblyAction.Link)]
        [InlineData("partial", AssemblyAction.Copy)]
        public void TrimModeFullAndPartial(string trimMode, AssemblyAction expectedDefaultAction)
        {
            var task = new MockTask()
            {
                TrimMode = trimMode
            };
            using (var driver = task.CreateDriver())
            {
                Assert.Equal(AssemblyAction.Link, driver.Context.TrimAction);
                Assert.Equal(expectedDefaultAction, driver.Context.DefaultAction);
            }
        }

        [Theory]
        [InlineData("full")]
        [InlineData("partial")]
        public void TrimModeAssemblyPaths(string trimMode)
        {
            var assemblyPaths = new ITaskItem[] {
                new TaskItem("Assembly1.dll", new Dictionary<string, string> {{ "IsTrimmable", "true" }}),
                new TaskItem("Assembly2.dll", new Dictionary<string, string>()),
                new TaskItem("Assembly3.dll", new Dictionary<string, string> {{ "IsTrimmable", "false" }}),
            };
            var task = new MockTask()
            {
                TrimMode = trimMode,
                AssemblyPaths = assemblyPaths
            };
            using var driver = task.CreateDriver();
            var context = driver.Context;
            var references = driver.GetReferenceAssemblies();
            Assert.Equal("", assemblyPaths[0].GetMetadata("TrimMode"));
            Assert.Equal(AssemblyAction.Link, context.Actions["Assembly1"]);
            Assert.Equal("", assemblyPaths[1].GetMetadata("TrimMode"));
            Assert.False(context.Actions.ContainsKey("Assembly2"));
            Assert.Equal("", assemblyPaths[2].GetMetadata("TrimMode"));
            Assert.Equal(AssemblyAction.Copy, context.Actions["Assembly3"]);
        }

        [Theory]
        [MemberData(nameof(AssemblyPathsCases))]
        public void TestAssemblyPaths(ITaskItem[] assemblyPaths)
        {
            var task = new MockTask()
            {
                AssemblyPaths = assemblyPaths
            };
            using (var driver = task.CreateDriver())
            {
                var context = driver.Context;

                var expectedReferences = assemblyPaths.Select(p => p.ItemSpec)
                    .GroupBy(p => Path.GetFileNameWithoutExtension(p))
                    .Select(g => g.First());
                var actualReferences = driver.GetReferenceAssemblies();
                Assert.Equal(expectedReferences.OrderBy(a => a), actualReferences.OrderBy(a => a));

                foreach (var item in assemblyPaths)
                {
                    var assemblyPath = item.ItemSpec;
                    var trimMode = item.GetMetadata("TrimMode");
                    if (String.IsNullOrEmpty(trimMode))
                        continue;

                    AssemblyAction expectedAction = (AssemblyAction)Enum.Parse(typeof(AssemblyAction), trimMode, ignoreCase: true);
                    AssemblyAction actualAction = context.Actions[Path.GetFileNameWithoutExtension(assemblyPath)];

                    Assert.Equal(expectedAction, actualAction);
                }
            }
        }

        [Fact]
        public void TestAssemblyPathsWithInvalidAction()
        {
            var task = new MockTask()
            {
                AssemblyPaths = new ITaskItem[] { new TaskItem("Assembly.dll", new Dictionary<string, string> { { "TrimMode", "invalid" } }) }
            };

            using (var driver = task.CreateDriver())
            {
                Assert.Equal(1031, driver.Logger.Messages[0].Code);
            }
        }

        // the InlineData string [] parameters are wrapped in object [] as described in https://github.com/xunit/xunit/issues/2060

        [Theory]
        [InlineData(new object[] { new string[] { "path/to/Assembly.dll" } })]
        [InlineData(new object[] { new string[] { "path with/spaces/Assembly.dll" } })]
        [InlineData(new object[] { new string[] { "path/to/Assembly With Spaces.dll" } })]
        public void TestReferenceAssemblyPaths(string[] referenceAssemblyPaths)
        {
            var task = new MockTask()
            {
                ReferenceAssemblyPaths = referenceAssemblyPaths.Select(p => new TaskItem(p)).ToArray()
            };
            using (var driver = task.CreateDriver())
            {
                var expectedReferences = referenceAssemblyPaths;
                var actualReferences = driver.GetReferenceAssemblies();
                Assert.Equal(expectedReferences.OrderBy(a => a), actualReferences.OrderBy(a => a));
                foreach (var reference in expectedReferences)
                {
                    var referenceName = Path.GetFileNameWithoutExtension(reference);
                    var actualAction = driver.Context.Actions[referenceName];
                    Assert.Equal(AssemblyAction.Skip, actualAction);
                }
            }
        }

        [Theory]
        [InlineData(new object[] { new string[] { "illink.dll" } })]
        [InlineData(new object[] { new string[] { "illink" } })]
        public void TestRootEntryPointAssemblyNames(string[] rootAssemblyNames)
        {
            var task = new MockTask()
            {
                RootAssemblyNames = rootAssemblyNames.Select(a => new TaskItem(a)).ToArray()
            };

            using (var driver = task.CreateDriver())
            {
                var expectedRoots = rootAssemblyNames;
                var actualRoots = driver.GetRootAssemblies();
                Assert.Equal(rootAssemblyNames.OrderBy(r => r), actualRoots.OrderBy(r => r));
            }
        }

        [Theory]
        [InlineData("path/to/directory")]
        [InlineData("path with/spaces")]
        public void TestOutputDirectory(string outputDirectory)
        {
            var task = new MockTask()
            {
                OutputDirectory = new TaskItem(outputDirectory)
            };
            using (var driver = task.CreateDriver())
            {
                var actualOutputDirectory = driver.Context.OutputDirectory;
                Assert.Equal(outputDirectory, actualOutputDirectory);
            }
        }

        [Theory]
        [InlineData(new object[] { new string[] { "combined_output.xml" } })]
        public void TestRootDescriptorFiles(string[] rootDescriptorFiles)
        {
            var task = new MockTask()
            {
                RootDescriptorFiles = rootDescriptorFiles.Select(f => new TaskItem(f)).ToArray()
            };
            using (var driver = task.CreateDriver())
            {
                var actualDescriptors = driver.GetRootDescriptors();
                Assert.Equal(rootDescriptorFiles.OrderBy(f => f), actualDescriptors.OrderBy(f => f));
            }
        }

        public static IEnumerable<object[]> OptimizationsCases()
        {
            foreach (var optimization in MockTask.OptimizationNames)
            {
                yield return new object[] { optimization, true };
                yield return new object[] { optimization, false };
            }
        }

        [Theory]
        [MemberData(nameof(OptimizationsCases))]
        public void TestGlobalOptimizations(string optimization, bool enabled)
        {
            var task = new MockTask();
            task.SetOptimization(optimization, enabled);
            // get the corresponding CodeOptimizations value
            using (var driver = task.CreateDriver())
            {
                Assert.True(driver.GetOptimizationName(optimization, out CodeOptimizations codeOptimizations));
                var actualValue = driver.Context.Optimizations.IsEnabled(codeOptimizations, assemblyName: null);
                Assert.Equal(enabled, actualValue);
            }
        }

        public static IEnumerable<object[]> PerAssemblyOptimizationsCases()
        {
            // test that we can individually enable/disable each optimization
            foreach (var optimization in MockTask.OptimizationNames)
            {
                yield return new object[] {
                    new ITaskItem [] {
                        new TaskItem("path/to/Assembly.dll", new Dictionary<string, string> {
                            { optimization, "True" }
                        })
                    }
                };
                yield return new object[] {
                    new ITaskItem [] {
                        new TaskItem("path/to/Assembly.dll", new Dictionary<string, string> {
                            { optimization, "False" }
                        })
                    }
                };
            }
            // complex case with multiple optimizations, assemblies
            yield return new object[] {
                new ITaskItem [] {
                    new TaskItem("path/to/Assembly1.dll", new Dictionary<string, string> {
                        { "Sealer", "True" },
                        { "BeforeFieldInit", "False" }
                    }),
                    new TaskItem("path/to/Assembly2.dll", new Dictionary<string, string> {
                        { "Sealer", "False" },
                        { "BeforeFieldInit", "True" }
                    })
                }
            };
        }

        [Theory]
        [MemberData(nameof(PerAssemblyOptimizationsCases))]
        public void TestPerAssemblyOptimizations(ITaskItem[] assemblyPaths)
        {
            var task = new MockTask()
            {
                AssemblyPaths = assemblyPaths
            };
            using (var driver = task.CreateDriver())
            {
                foreach (var item in assemblyPaths)
                {
                    var assemblyName = Path.GetFileNameWithoutExtension(item.ItemSpec);
                    foreach (var optimization in MockTask.OptimizationNames)
                    {
                        Assert.True(driver.GetOptimizationName(optimization, out CodeOptimizations codeOptimizations));
                        var optimizationValue = item.GetMetadata(optimization);
                        if (String.IsNullOrEmpty(optimizationValue))
                            continue;
                        var enabled = Boolean.Parse(optimizationValue);
                        var actualValue = driver.Context.Optimizations.IsEnabled(codeOptimizations, assemblyName: assemblyName);
                        Assert.Equal(enabled, actualValue);
                    }
                }
            }
        }

        public static IEnumerable<object[]> SingleWarnCases => new List<object[]> {
            new object[] {
                true,
                new ITaskItem [] {
                    new TaskItem("AssemblyTrue.dll", new Dictionary<string, string> { { "TrimmerSingleWarn", "true" } } ),
                    new TaskItem("AssemblyFalse.dll", new Dictionary<string, string> { { "TrimmerSingleWarn", "false" } } )
                },
            },
            new object [] {
                false,
                new ITaskItem [] {
                    new TaskItem("AssemblyTrue.dll", new Dictionary<string, string> { { "TrimmerSingleWarn", "true" } } ),
                    new TaskItem("AssemblyFalse.dll", new Dictionary<string, string> { { "TrimmerSingleWarn", "false" } } )
                }
            }
        };

        [Theory]
        [MemberData(nameof(SingleWarnCases))]
        public void TestSingleWarn(bool singleWarn, ITaskItem[] assemblyPaths)
        {
            var task = new MockTask()
            {
                AssemblyPaths = assemblyPaths,
                SingleWarn = singleWarn
            };
            using (var driver = task.CreateDriver())
            {
                Assert.Equal(singleWarn, driver.Context.GeneralSingleWarn);
                var expectedSingleWarn = assemblyPaths.ToDictionary(
                    p => Path.GetFileNameWithoutExtension(p.ItemSpec),
                    p => bool.Parse(p.GetMetadata("TrimmerSingleWarn"))
                );
                Assert.Equal(expectedSingleWarn, driver.Context.SingleWarn);
            }
        }

        [Fact]
        public void TestInvalidPerAssemblyOptimizations()
        {
            var task = new MockTask()
            {
                AssemblyPaths = new ITaskItem[] {
                    new TaskItem("path/to/Assembly.dll", new Dictionary<string, string> {
                        { "Sealer", "invalid" }
                    })
                }
            };
            Assert.Throws<ArgumentException>(() => task.CreateDriver());
        }

        [Fact]
        public void TestOptimizationsDefaults()
        {
            var task = new MockTask();
            using (var driver = task.CreateDriver())
            {
                var expectedOptimizations = driver.GetDefaultOptimizations();
                var actualOptimizations = driver.Context.Optimizations.Global;
                Assert.Equal(expectedOptimizations, actualOptimizations);
            }
        }

        [Fact]
        public void CheckGlobalOptimizationsMatchPerAssemblyOptimizations()
        {
            var task = new MockTask();
            var optimizationMetadataNames = MockTask.OptimizationNames;
            var optimizationPropertyNames = MockTask.GetOptimizationPropertyNames();
            Assert.Equal(optimizationMetadataNames.OrderBy(o => o), optimizationPropertyNames.OrderBy(o => o));
        }

        [Theory]
        [InlineData("IL2001;IL2002;IL2003;IL2004", 4)]
        [InlineData("IL2001 IL2002 IL2003 IL2004", 4)]
        [InlineData("IL2001,IL2002,IL2003,IL2004", 4)]
        [InlineData("IL2001,IL2002;IL2003 IL2004", 4)]
        [InlineData("IL2001,IL2002,IL8000,IL1003", 4)]
        [InlineData("IL20000,IL02000", 2)]
        [InlineData("   IL2001\n  IL2002;\n \tIL2003", 3)]
        public void TestValidNoWarn(string noWarn, int validNoWarns)
        {
            var task = new MockTask()
            {
                NoWarn = noWarn
            };
            using (var driver = task.CreateDriver())
            {
                var actualUsedNoWarns = driver.Context.NoWarn;
                Assert.Equal(validNoWarns, actualUsedNoWarns.Count);
            }
        }

        [Theory]
        [InlineData("0", WarnVersion.ILLink0)]
        [InlineData("5", WarnVersion.ILLink5)]
        [InlineData("6", (WarnVersion)6)]
        [InlineData("9999", WarnVersion.Latest)]
        public void TestWarn(string warnArg, WarnVersion expectedVersion)
        {
            var task = new MockTask()
            {
                Warn = warnArg
            };
            using (var driver = task.CreateDriver())
            {
                Assert.Equal(expectedVersion, driver.Context.WarnVersion);
            }
        }

#nullable enable
        [Theory]
        [InlineData(true, null, null, new int[] { }, new int[] { })]
        [InlineData(false, "IL1001,IL2000,IL2054,IL2022", null,
            new int[] { 1001, 2000, 2054, 2022 }, new int[] { })]
        [InlineData(false, "IL2023,IL6000;IL5042 IL2040", "IL4000,IL4001;IL4002 IL4003",
            new int[] { 2023, 2040, 5042, 6000 }, new int[] { 4000, 4001, 4002, 4003 })]
        [InlineData(false, "IL3000;IL3000;ABCD", "IL2005 IL3005 IL2005",
            new int[] { 3000 }, new int[] { 2005, 3005 })]
        [InlineData(true, null, "IL2067", new int[] { }, new int[] { 2067 })]
        [InlineData(true, "IL2001", "IL2001", new int[] { }, new int[] { 2001 })]
        [InlineData(false, "IL1001;\n\t IL1002\n\t IL1003", null,
            new int[] { 1001, 1002, 1003 }, new int[] { })]
        public void TestWarningsAsErrors(bool treatWarningsAsErrors, string? warningsAsErrors, string? warningsNotAsErrors, int[] warnAsError, int[] warnNotAsError)
        {
            var task = new MockTask()
            {
                TreatWarningsAsErrors = treatWarningsAsErrors,
                WarningsAsErrors = warningsAsErrors,
                WarningsNotAsErrors = warningsNotAsErrors
            };

            using (var driver = task.CreateDriver())
            {
                var actualWarnAsError = driver.Context.WarnAsError;
                var actualGeneralWarnAsError = driver.Context.GeneralWarnAsError;
                Assert.Equal(warnAsError.Length + warnNotAsError.Length, actualWarnAsError.Count);
                Assert.Equal(treatWarningsAsErrors, actualGeneralWarnAsError);
                if (warnAsError.Length > 0)
                {
                    foreach (var warningCode in warnAsError)
                        Assert.True(actualWarnAsError.ContainsKey(warningCode) && actualWarnAsError[warningCode] == true);
                }

                if (warnNotAsError.Length > 0)
                {
                    foreach (var warningCode in warnNotAsError)
                        Assert.True(actualWarnAsError.ContainsKey(warningCode) && actualWarnAsError[warningCode] == false);
                }
            }
        }
#nullable restore

        public static IEnumerable<object[]> CustomDataCases => new List<object[]> {
            new object [] {
                new ITaskItem [] {
                    new TaskItem("DataName", new Dictionary<string, string> { { "Value", "DataValue" } })
                },
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem("DataName", new Dictionary<string, string> { { "Value", "DataValue" } }),
                    new TaskItem("DataName", new Dictionary<string, string> { { "Value", "DataValue2" } })
                },
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem("DataName1", new Dictionary<string, string> { { "Value", "DataValue1" } }),
                    new TaskItem("DataName2", new Dictionary<string, string> { { "Value", "DataValue2" } })
                },
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem("DataName", new Dictionary<string, string> { { "Value", "data value with spaces" } })
                },
            },
        };

        [Theory]
        [MemberData(nameof(CustomDataCases))]
        public void TestCustomData(ITaskItem[] customData)
        {
            var task = new MockTask()
            {
                CustomData = customData
            };
            using (var driver = task.CreateDriver())
            {
                var expectedCustomData = customData.Select(c => new { Key = c.ItemSpec, Value = c.GetMetadata("Value") })
                    .GroupBy(c => c.Key)
                    .Select(c => c.Last())
                    .ToDictionary(c => c.Key, c => c.Value);
                var actualCustomData = driver.GetCustomData();
                Assert.Equal(expectedCustomData, actualCustomData);
            }
        }

        public static IEnumerable<object[]> FeatureSettingsCases => new List<object[]> {
            new object [] {
                new ITaskItem [] {
                    new TaskItem("FeatureName", new Dictionary<string, string> { { "Value", "true" } })
                },
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem("FeatureName", new Dictionary<string, string> { { "Value", "true" } }),
                    new TaskItem("FeatureName", new Dictionary<string, string> { { "Value", "false" } })
                },
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem("FeatureName1", new Dictionary<string, string> { { "value", "true" } }),
                    new TaskItem("FeatureName2", new Dictionary<string, string> { { "value", "false" } }),
                },
            },
        };

        [Theory]
        [MemberData(nameof(FeatureSettingsCases))]
        public void TestFeatureSettings(ITaskItem[] featureSettings)
        {
            var task = new MockTask()
            {
                FeatureSettings = featureSettings
            };
            using (var driver = task.CreateDriver())
            {
                var expectedSettings = featureSettings.Select(f => new { Feature = f.ItemSpec, Value = f.GetMetadata("Value") })
                    .GroupBy(f => f.Feature)
                    .Select(f => f.Last())
                    .ToDictionary(f => f.Feature, f => bool.Parse(f.Value));
                var actualSettings = driver.Context.FeatureSettings;
                Assert.Equal(expectedSettings, actualSettings);
            }
        }

        [Fact]
        public void TestInvalidFeatureSettings()
        {
            var task = new MockTask()
            {
                FeatureSettings = new ITaskItem[] { new TaskItem("FeatureName") }
            };
            Assert.Throws<ArgumentException>(() => task.CreateDriver());
        }

        [Fact]
        public void TestExtraArgs()
        {
            var task = new MockTask()
            {
                TrimMode = "copy",
                ExtraArgs = "--trim-mode copyused"
            };
            using (var driver = task.CreateDriver())
            {
                Assert.Equal(AssemblyAction.Link, driver.Context.DefaultAction);
                // Check that ExtraArgs can override TrimMode
                Assert.Equal(AssemblyAction.CopyUsed, driver.Context.TrimAction);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TestDumpDependencies(bool dumpDependencies)
        {
            var task = new MockTask()
            {
                DumpDependencies = dumpDependencies
            };
            using (var driver = task.CreateDriver())
            {
                Assert.Equal(dumpDependencies, driver.GetDependencyRecorders()?.Single() == MockXmlDependencyRecorder.Singleton);
            }
        }

        [Theory]
        [InlineData("Xml")]
        [InlineData("xml")]
        [InlineData("dgml")]
        [InlineData("Txt")]
        public void TestDependenciesFileFormat(string fileFormat)
        {
            var task = new MockTask()
            {
                DumpDependencies = true,
                DependenciesFileFormat = fileFormat
            };
            // translate string to enum
            // check if enum matches output file format of recorder
            using (var driver = task.CreateDriver())
            {
                switch (fileFormat.ToLower())
                {
                    case "xml":
                        Assert.Equal(MockXmlDependencyRecorder.Singleton, driver.GetDependencyRecorders()?.Single());
                        break;
                    case "dgml":
                        Assert.Equal(MockDgmlDependencyRecorder.Singleton, driver.GetDependencyRecorders()?.Single());
                        break;
                    default:
                        Assert.Equal(1047, driver.Logger.Messages[0].Code);
                        break;
                }
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TestRemoveSymbols(bool removeSymbols)
        {
            var task = new MockTask()
            {
                RemoveSymbols = removeSymbols
            };
            using (var driver = task.CreateDriver())
            {
                Assert.NotEqual(removeSymbols, driver.Context.LinkSymbols);
            }
        }

        [Fact]
        public void TestRemoveSymbolsDefault()
        {
            var task = new MockTask();
            using (var driver = task.CreateDriver())
            {
                Assert.False(driver.Context.LinkSymbols);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TestPreserveSymbolPaths(bool preserveSymbolPaths)
        {
            var task = new MockTask()
            {
                PreserveSymbolPaths = preserveSymbolPaths
            };
            using (var driver = task.CreateDriver())
            {
                Assert.Equal(preserveSymbolPaths, driver.Context.PreserveSymbolPaths);
            }
        }

        [Fact]
        public void TestPreserveSymbolPathsDefault()
        {
            var task = new MockTask();
            using (var driver = task.CreateDriver())
            {
                Assert.False(driver.Context.PreserveSymbolPaths);
            }
        }

        [Fact]
        public void TestKeepCustomMetadata()
        {
            var task = new MockTask()
            {
                KeepMetadata = new ITaskItem[] { new TaskItem("parametername") }
            };

            using (var driver = task.CreateDriver())
            {
                Assert.Equal(MetadataTrimming.None, driver.Context.MetadataTrimming);
            }
        }

        [Theory]
        [InlineData("copy")]
        [InlineData("link")]
        [InlineData("copyused")]
        public void TestGlobalTrimMode(string trimMode)
        {
            var task = new MockTask()
            {
                TrimMode = trimMode
            };
            using (var driver = task.CreateDriver())
            {
                var expectedAction = (AssemblyAction)Enum.Parse(typeof(AssemblyAction), trimMode, ignoreCase: true);
                Assert.Equal(expectedAction, driver.Context.TrimAction);
                Assert.Equal(AssemblyAction.Link, driver.Context.DefaultAction);
            }
        }

        [Theory]
        [InlineData("copy")]
        [InlineData("link")]
        [InlineData("copyused")]
        public void TestDefaultAction(string defaultAction)
        {
            var task = new MockTask()
            {
                DefaultAction = defaultAction
            };
            using (var driver = task.CreateDriver())
            {
                var expectedAction = (AssemblyAction)Enum.Parse(typeof(AssemblyAction), defaultAction, ignoreCase: true);
                Assert.Equal(expectedAction, driver.Context.DefaultAction);
                Assert.Equal(AssemblyAction.Link, driver.Context.TrimAction);
            }
        }

        [Fact]
        public void TestInvalidDefaultAction()
        {
            var task = new MockTask()
            {
                TrimMode = "invalid"
            };

            using (var driver = task.CreateDriver())
            {
                Assert.Equal(1031, driver.Logger.Messages[0].Code);
            }
        }

        public static IEnumerable<object[]> CustomStepsCases => new List<object[]> {
            new object [] {
                new ITaskItem [] {
                    new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                        { "Type", "ILLink.Tasks.Tests.MockCustomStep" }
                    })
                },
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                        { "Type", "ILLink.Tasks.Tests.MockCustomStep" },
                        { "BeforeStep", "MarkStep" }
                    })
                },
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                        { "type", "ILLink.Tasks.Tests.MockCustomStep" },
                        { "beforebtep", "MarkStep" }
                    })
                },
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                        { "Type", "ILLink.Tasks.Tests.MockCustomStep" },
                        { "AfterStep", "MarkStep" }
                    })
                },
            },
            new object [] {
                new ITaskItem [] {
                    new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                        { "Type", "ILLink.Tasks.Tests.MockCustomStep" },
                        { "BeforeStep", "MarkStep" }
                    }),
                    new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                        { "Type", "ILLink.Tasks.Tests.MockCustomStep" },
                        { "AfterStep", "MarkStep" }
                    })
                },
            }
        };

        [Theory]
        [MemberData(nameof(CustomStepsCases))]
        public void TestCustomSteps(ITaskItem[] customSteps)
        {
            var task = new MockTask()
            {
                CustomSteps = customSteps
            };
            using (var driver = task.CreateDriver())
            {
                foreach (var customStep in customSteps)
                {
                    var stepType = customStep.GetMetadata("Type");
                    var stepName = stepType.Substring(stepType.LastIndexOf(Type.Delimiter) + 1);
                    var beforeStepName = customStep.GetMetadata("BeforeStep");
                    var afterStepName = customStep.GetMetadata("AfterStep");
                    Assert.True(String.IsNullOrEmpty(beforeStepName) || String.IsNullOrEmpty(afterStepName));

                    var actualStepNames = driver.Context.Pipeline.GetSteps().Select(s => s.GetType().Name);
                    if (!String.IsNullOrEmpty(beforeStepName))
                    {
                        Assert.Contains(beforeStepName, actualStepNames);
                        Assert.Equal(stepName, actualStepNames.TakeWhile(s => s != beforeStepName).Last());
                    }
                    else if (!String.IsNullOrEmpty(afterStepName))
                    {
                        Assert.Contains(afterStepName, actualStepNames);
                        Assert.Equal(stepName, actualStepNames.SkipWhile(s => s != afterStepName).ElementAt(1));
                    }
                    else
                    {
                        Assert.Equal(stepName, actualStepNames.Last());
                    }
                }
            }
        }

        [Fact]
        public void TestCustomStepsWithBeforeAndAfterSteps()
        {
            var customSteps = new ITaskItem[] {
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockCustomStep" },
                    { "BeforeStep", "MarkStep" },
                    { "AfterStep", "MarkStep" }
                })
            };
            var task = new MockTask()
            {
                CustomSteps = customSteps
            };
            Assert.Throws<ArgumentException>(() => task.CreateDriver());
        }

        [Fact]
        public void TestCustomStepOrdering()
        {
            var customSteps = new ITaskItem[] {
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockCustomStep" },
                    { "BeforeStep", "MarkStep" }
                }),
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockCustomStep2" },
                    { "BeforeStep", "MarkStep" }
                }),
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockCustomStep3" },
                    { "AfterStep", "MarkStep" }
                }),
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockCustomStep4" },
                    { "AfterStep", "MarkStep" }
                }),
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockCustomStep5" },
                }),
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockCustomStep6" },
                }),
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockMarkHandler" }
                }),
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockMarkHandler2" },
                    { "BeforeStep", "MockMarkHandler" }
                }),
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockMarkHandler3" },
                    { "AfterStep", "MockMarkHandler2" }
                }),
                new TaskItem(Assembly.GetExecutingAssembly().Location, new Dictionary<string, string> {
                    { "Type", "ILLink.Tasks.Tests.MockMarkHandler4" }
                }),
            };
            var task = new MockTask()
            {
                CustomSteps = customSteps
            };
            using (var driver = task.CreateDriver())
            {
                var actualSteps = driver.Context.Pipeline.GetSteps().Select(s => s.GetType().Name).ToList();
                Assert.Equal(new List<string> {
                    "MockCustomStep",
                    "MockCustomStep2",
                    "MarkStep",
                    "MockCustomStep4",
                    "MockCustomStep3",
                }, actualSteps.Skip(actualSteps.IndexOf("MarkStep") - 2).Take(5).ToList());
                Assert.Equal(new List<string> {
                    "MockCustomStep5",
                    "MockCustomStep6"
                }, actualSteps.TakeLast(2).ToList());
                var actualMarkHandlers = driver.Context.Pipeline.MarkHandlers.Select(h => h.GetType().Name).ToList();
                Assert.Equal(new List<string> {
                    "MockMarkHandler2",
                    "MockMarkHandler3",
                    "MockMarkHandler",
                    "MockMarkHandler4"
                }, actualMarkHandlers.TakeLast(4).ToList());
            }
        }

        [Fact]
        public void TestCustomStepsMissingType()
        {
            var customSteps = new ITaskItem[] {
                new TaskItem(Assembly.GetExecutingAssembly().Location)
            };
            var task = new MockTask()
            {
                CustomSteps = customSteps
            };

            Assert.Throws<ArgumentException>(() => task.CreateDriver());
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void TaskPreparesEmptyOutputDirectory(bool exists, bool populated)
        {
            using var test = new OutputDirectoryTest();
            if (exists)
                Directory.CreateDirectory(test.Output);
            if (populated)
            {
                Directory.CreateDirectory(Path.Combine(test.Output, "fr"));
                Directory.CreateDirectory(Path.Combine(test.Output, "empty"));
                File.WriteAllText(Path.Combine(test.Output, "old.dll"), "old assembly");
                File.WriteAllText(Path.Combine(test.Output, "old.dll.config"), "old configuration");
                File.WriteAllText(Path.Combine(test.Output, "fr", "old.resources.dll"), "old satellite");
            }
            string sibling = Path.Combine(test.Root, "unrelated.txt");
            File.WriteAllText(sibling, "keep");

            Assert.True(test.Task.Execute());
            Assert.True(Directory.Exists(test.Output));
            Assert.Empty(Directory.EnumerateFileSystemEntries(test.Output));
            Assert.Equal("keep", File.ReadAllText(sibling));
            Assert.Empty(test.BuildEngine.Errors);
        }

        [Fact]
        public void TaskOutputPreparationFailureDoesNotRunTool()
        {
            using var test = new OutputDirectoryTest();
            File.WriteAllText(test.Output, "not a directory");

            Assert.False(test.Task.Execute());
            Assert.Equal("not a directory", File.ReadAllText(test.Output));
            Assert.Contains(test.BuildEngine.Errors, error => error.Message.Contains(test.Output));
            Assert.Empty(test.Task.Messages);
        }

        [Theory]
        [InlineData("equal-directory")]
        [InlineData("cache-in-output")]
        [InlineData("output-in-cache")]
        public void TaskRejectsOverlappingCacheBeforePreparingOutputs(string overlap)
        {
            RemoteExecutor.Invoke(static value =>
            {
                using var test = new OutputDirectoryTest();
                string input = Path.Combine(test.Root, "Input.dll");
                WriteTestAssembly(input);
                var task = test.Task;
                task.AssemblyPaths = new ITaskItem[] { new TaskItem(input, new Dictionary<string, string> { { "TrimMode", "copy" } }) };
                task.RootAssemblyNames = new ITaskItem[] { new TaskItem("Input") };
                task.ExtraArgs = null;
                string cacheDirectory = value switch
                {
                    "equal-directory" => test.Output,
                    "cache-in-output" => Path.Combine(test.Output, "cache"),
                    "output-in-cache" => Path.Combine(test.Root, "cache"),
                    _ => throw new InvalidOperationException()
                };
                string outputDirectory = value == "output-in-cache"
                    ? Path.Combine(cacheDirectory, "linked output") : test.Output;
                task.OutputDirectory = new TaskItem(outputDirectory);
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "true");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);
                string source = Path.Combine(test.Root, "cached outputs");
                Directory.CreateDirectory(source);
                File.Copy(input, Path.Combine(source, "Input.dll"));
                var cache = new InvocationCache(cacheDirectory, task.Log, "ILLink");
                string key = new string('a', 64);
                cache.Store(key, InvocationOutputs.FromDirectory(source));
                string cachedImage = Path.Combine(cacheDirectory, InvocationCacheEntry.VersionDirectory, key, "outputs", "Input.dll");
                Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(cachedImage));
                Directory.CreateDirectory(outputDirectory);
                string stale = Path.Combine(outputDirectory, "stale.dll");
                File.WriteAllText(stale, "untouched");

                Assert.False(task.Execute());

                Assert.Equal("untouched", File.ReadAllText(stale));
                Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(cachedImage));
                Assert.Contains(test.BuildEngine.Errors, error =>
                    error.Code == "MSB6001" && error.Message.Contains("The cache and output directories must not contain each other."));
                Assert.Empty(task.Messages);
            }, overlap).Dispose();
        }

        [Theory]
        [InlineData(null)]
        [InlineData("-o")]
        [InlineData("-out")]
        public void TaskWritesOutputsWithConfiguredOwnership(string outputOption)
        {
            using var test = new OutputDirectoryTest();
            string input = Path.Combine(test.Root, "Input.dll");
            using (var assembly = Mono.Cecil.AssemblyDefinition.CreateAssembly(
                new Mono.Cecil.AssemblyNameDefinition("Input", new Version(1, 0)), "Input", Mono.Cecil.ModuleKind.Dll))
            {
                assembly.Write(input);
            }

            test.Task.AssemblyPaths = new ITaskItem[]
            {
                new TaskItem(input, new Dictionary<string, string> { { "TrimMode", "copy" } })
            };
            test.Task.RootAssemblyNames = new ITaskItem[] { new TaskItem("Input") };
            string alternateOutput = Path.Combine(test.Root, "alternate output");
            Directory.CreateDirectory(alternateOutput);
            string unrelated = Path.Combine(alternateOutput, "unrelated.txt");
            File.WriteAllText(unrelated, "keep");
            test.Task.ExtraArgs = outputOption is null ? null : $"{outputOption} \"{alternateOutput}\"";
            string outputAssembly = Path.Combine(test.Output, "Input.dll");

            Assert.True(test.Task.Execute(), string.Join(Environment.NewLine, test.Task.Messages.Select(message => message.Line)));
            Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(outputAssembly));
            Assert.False(File.Exists(Path.Combine(alternateOutput, "Input.dll")));
            Assert.True(Directory.Exists(test.Output));
            string stale = Path.Combine(test.Output, "nested", "stale.txt");
            for (int i = 0; i < 2; i++)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(stale));
                File.WriteAllText(stale, "old output");
                File.WriteAllText(outputAssembly, "replace with current output");
                Assert.True(test.Task.Execute(), string.Join(Environment.NewLine, test.Task.Messages.Select(message => message.Line)));
                Assert.False(File.Exists(stale));
                Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(outputAssembly));
                Assert.False(File.Exists(Path.Combine(alternateOutput, "Input.dll")));
                Assert.Equal("keep", File.ReadAllText(unrelated));
            }
        }

        [Fact]
        public void TestErrorHandling()
        {
            using var test = new OutputDirectoryTest();
            Directory.CreateDirectory(test.Output);
            string stale = Path.Combine(test.Output, "stale.dll");
            File.WriteAllText(stale, "old assembly");
            test.Task.ExtraArgs = null;

            Assert.False(test.Task.Execute());
            Assert.False(File.Exists(stale));
            Assert.Contains(test.Task.Messages, message =>
                message.Line.Contains("No input files were specified"));
        }

        [Fact]
        public void CacheHasNoTaskParameters()
        {
            Assert.DoesNotContain(typeof(ILLink).GetProperties(), property => property.Name.Contains("Cache"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CacheOptionsAreNotLinkerArguments(bool enableCache)
        {
            RemoteExecutor.Invoke(static value =>
            {
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", null);
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", null);
                string arguments = new MockTask().GetResponseFileCommands();
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", value);
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", "cache directory");

                Assert.Equal(arguments, new MockTask().GetResponseFileCommands());
            }, enableCache.ToString()).Dispose();
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void TaskDoesNotCacheUnsupportedOrFailedInvocations(bool enableCache, bool succeeds)
        {
            RemoteExecutor.Invoke(static (enabled, success) =>
            {
                bool succeeds = bool.Parse(success);
                using var test = new OutputDirectoryTest();
                string cacheDirectory = Path.Combine(test.Root, "cache");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", enabled);
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);
                var task = test.Task;
                task.ExtraArgs = succeeds ? "--help" : null;
                Directory.CreateDirectory(test.Output);
                string stale = Path.Combine(test.Output, "stale.dll");
                File.WriteAllText(stale, "old output");

                Assert.Equal(succeeds, task.Execute());
                Assert.False(File.Exists(stale));
                Assert.Equal(succeeds ? 0 : 1, task.ExitCode);
                Assert.Contains(task.Messages, message =>
                    message.Line.Contains(succeeds ? "illink [options]" : "No input files were specified"));
                Assert.Equal(bool.Parse(enabled) && succeeds, test.BuildEngine.Messages.Any(message =>
                    message.Message.StartsWith("ILLink cache bypassed: extra arguments")));
                Assert.False(Directory.Exists(cacheDirectory));
            }, enableCache.ToString(), succeeds.ToString()).Dispose();
        }

        [Theory]
        [InlineData("inputs/Input.dll")]
        [InlineData("inputs/Reference.dll")]
        [InlineData("roots.xml")]
        [InlineData("host/dotnet")]
        public void CacheKeyTracksFileContentsNotTimestamps(string relativePath)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            Assert.Matches("^[0-9a-f]{64}$", original);

            string file = Path.Combine(test.Root, relativePath);
            DateTime timestamp = File.GetLastWriteTimeUtc(file);
            File.SetLastWriteTimeUtc(file, timestamp.AddHours(-1));
            Assert.True(test.Task.TryGetCacheKey(host, out string afterTouch));
            Assert.Equal(original, afterTouch);

            byte[] contents = File.ReadAllBytes(file);
            contents[contents.Length - 1] ^= 1;
            File.WriteAllBytes(file, contents);
            File.SetLastWriteTimeUtc(file, timestamp);
            Assert.True(test.Task.TryGetCacheKey(host, out string afterChange));
            Assert.NotEqual(original, afterChange);
        }

        [Theory]
        [InlineData("--link-attributes", 0)]
        [InlineData("--link-attributes", 1)]
        [InlineData("--substitutions", 0)]
        [InlineData("--substitutions", 1)]
        public void CacheKeyTracksRuntimeXmlFiles(string option, int changedFile)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string[] linkAttributesFiles =
            {
                Path.Combine(test.Root, "first link attributes.xml"),
                Path.Combine(test.Root, "second link attributes.xml")
            };
            foreach (string file in linkAttributesFiles)
                File.WriteAllText(file, "contents");

            test.Task.ExtraArgs = $" --ignore-link-attributes true {option} \"{linkAttributesFiles[0]}\" {option} \"{linkAttributesFiles[1]}\"";
            Assert.True(test.Task.TryGetCacheKey(host, out string original));

            File.AppendAllText(linkAttributesFiles[changedFile], "changed");
            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.NotEqual(original, changed);
        }

        [Theory]
        [InlineData(".dll")]
        [InlineData(".exe")]
        [InlineData(".winmd")]
        public void CacheKeyTracksRuntimeSearchDirectoryCandidates(string extension)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string first = Path.Combine(test.Root, "first search directory");
            string second = Path.Combine(test.Root, "second search directory");
            Directory.CreateDirectory(first);
            Directory.CreateDirectory(second);
            test.Task.ExtraArgs = $"--ignore-link-attributes true -d \"{first}\" -d \"{second}\"";
            Assert.True(test.Task.TryGetCacheKey(host, out string empty));

            string candidate = Path.Combine(second, "Dependency" + extension);
            WriteTestAssembly(candidate);
            Assert.True(test.Task.TryGetCacheKey(host, out string added));
            Assert.NotEqual(empty, added);
            WriteTestAssembly(candidate, "changed");
            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.NotEqual(added, changed);

            string earlierCandidate = Path.Combine(first, Path.GetFileName(candidate));
            File.Copy(candidate, earlierCandidate);
            Assert.True(test.Task.TryGetCacheKey(host, out string shadowed));
            Assert.NotEqual(changed, shadowed);
            test.Task.ExtraArgs = $"--ignore-link-attributes true -d \"{second}\" -d \"{first}\"";
            Assert.True(test.Task.TryGetCacheKey(host, out string reordered));
            Assert.NotEqual(shadowed, reordered);

            File.Delete(candidate);
            File.Delete(earlierCandidate);
            test.Task.ExtraArgs = $"--ignore-link-attributes true -d \"{first}\" -d \"{second}\"";
            Assert.True(test.Task.TryGetCacheKey(host, out string removed));
            Assert.Equal(empty, removed);
        }

        [Theory]
        [InlineData("Dependency.dll.config")]
        [InlineData("fr/Dependency.resources.dll")]
        public void CacheKeyTracksRuntimeSearchDirectorySidecars(string relativePath)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string directory = Path.Combine(test.Root, "search");
            Directory.CreateDirectory(directory);
            WriteTestAssembly(Path.Combine(directory, "Dependency.dll"));
            test.Task.ExtraArgs = $"--ignore-link-attributes true -d \"{directory}\"";
            Assert.True(test.Task.TryGetCacheKey(host, out string original));

            string sidecar = Path.Combine(directory, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(sidecar));
            File.WriteAllText(sidecar, "contents");
            Assert.True(test.Task.TryGetCacheKey(host, out string added));
            Assert.NotEqual(original, added);
            File.AppendAllText(sidecar, "changed");
            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.NotEqual(added, changed);
            File.Delete(sidecar);
            Assert.True(test.Task.TryGetCacheKey(host, out string removed));
            Assert.Equal(original, removed);
        }

        [Theory]
        [InlineData("missing-directory")]
        [InlineData("invalid-candidate")]
        [InlineData("metadata-less-candidate")]
        public void CacheKeyBypassesUnmodeledSearchDirectoryInputs(string reason)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string directory = Path.Combine(test.Root, "search");
            if (reason != "missing-directory")
            {
                Directory.CreateDirectory(directory);
                string candidate = Path.Combine(directory, "Dependency.dll");
                if (reason == "invalid-candidate")
                    File.WriteAllText(candidate, "invalid");
                else
                    WriteMetadataLessPE(candidate);
            }
            test.Task.ExtraArgs = $"--ignore-link-attributes true -d \"{directory}\"";

            Assert.False(test.Task.TryGetCacheKey(host, out string key));
            Assert.Empty(key);
            Assert.Contains(test.BuildEngine.Messages, message =>
                message.Message.StartsWith("ILLink cache bypassed: input identity could not be computed:"));
        }

        [Theory]
        [InlineData("--ignore-link-attributes true")]
        [InlineData("--ignore-link-attributes true --ignore-substitutions true")]
        [InlineData("--ignore-link-attributes true --ignore-substitutions false")]
        [InlineData("--ignore-link-attributes true --feature TestFeature true")]
        [InlineData("--ignore-link-attributes true --feature TestFeature false")]
        public void CacheKeyAllowsRuntimeExtraArguments(string extraArgs)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            test.Task.ExtraArgs = extraArgs;

            Assert.True(test.Task.TryGetCacheKey(host, out string key));
            Assert.Matches("^[0-9a-f]{64}$", key);
            Assert.Contains(extraArgs, test.Task.CacheInvocation.Value.ResponseFile);
        }

        [Theory]
        [InlineData("--ignore-substitutions true", "--ignore-substitutions false")]
        [InlineData("--feature TestFeature true", "--feature TestFeature false")]
        [InlineData("--feature First true", "--feature Second true")]
        [InlineData("--feature TestFeature true --feature TestFeature false",
                    "--feature TestFeature false --feature TestFeature true")]
        public void CacheKeyTracksExtraArgumentSettingsAndOrder(string first, string second)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            test.Task.ExtraArgs = "--ignore-link-attributes true " + first;
            Assert.True(test.Task.TryGetCacheKey(host, out string before));
            test.Task.ExtraArgs = "--ignore-link-attributes true " + second;
            Assert.True(test.Task.TryGetCacheKey(host, out string after));
            Assert.NotEqual(before, after);
        }

        [Theory]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(1, true)]
        [InlineData(2, true)]
        public void CacheKeyBypassesEscapedQuotesInExtraArgs(int trailingBackslashes, bool disjointRoots)
        {
            using var test = new OutputDirectoryTest();
            using var outside = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            if (disjointRoots)
            {
                test.Task.SourceRoots = test.Task.SourceRoots.Append(
                    new TaskItem(outside.Root, new Dictionary<string, string> { { "MappedPath", "/_1/" } })).ToArray();
            }
            string directory = Path.Combine(test.Root, "search" + new string('\\', trailingBackslashes));
            Directory.CreateDirectory(directory);
            test.Task.ExtraArgs = $"--ignore-link-attributes true -d \"{directory}\"";
            string originalResponse = test.Task.GetResponseFileCommands();
            Assert.False(test.Task.TryGetCacheKey(host, out string key));
            Assert.Empty(key);
            Assert.Null(test.Task.CacheInvocation);
            Assert.Equal(originalResponse, test.Task.GetResponseFileCommands());
            Assert.Contains(test.BuildEngine.Messages, message =>
                message.Message.StartsWith("ILLink cache bypassed: extra arguments are not supported."));
        }

        [Theory]
        [InlineData("root", "nested/Dependency", true)]
        [InlineData("root", "Input.dll", true)]
        [InlineData("root", "Input.exe", true)]
        [InlineData("descriptor", "nested/Dependency", true)]
        [InlineData("descriptor", "nested/Dependency, Version=1.0.0.0", true)]
        [InlineData("attributes", "../Dependency", true)]
        [InlineData("substitutions", "C:\\Dependency", true)]
        [InlineData("reference", "nested/Dependency", false)]
        public void CacheKeyOnlyBypassesPathShapedMetadataReferences(string source, string name, bool eligible)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            if (source == "reference")
            {
                string input = test.Task.AssemblyPaths[0].ItemSpec;
                using var output = new MemoryStream();
                using (var assembly = Mono.Cecil.AssemblyDefinition.ReadAssembly(input))
                {
                    assembly.MainModule.AssemblyReferences.Add(new Mono.Cecil.AssemblyNameReference(name, new Version(1, 0)));
                    assembly.Write(output);
                }
                File.WriteAllBytes(input, output.ToArray());
            }
            else if (source == "root")
            {
                test.Task.RootAssemblyNames = new ITaskItem[] { new TaskItem(name) };
            }
            else
            {
                string xml = Path.Combine(test.Root, "path-shaped.xml");
                File.WriteAllText(xml, $"<linker><assembly fullname=\"{name}\" /></linker>");
                if (source == "descriptor")
                    test.Task.RootDescriptorFiles = new ITaskItem[] { new TaskItem(xml) };
                else
                    test.Task.ExtraArgs = $"--ignore-link-attributes true --{(source == "attributes" ? "link-attributes" : "substitutions")} \"{xml}\"";
            }

            Assert.Equal(eligible, test.Task.TryGetCacheKey(host, out string key));
            Assert.Equal(eligible ? 64 : 0, key.Length);
            if (!eligible)
                Assert.Contains(test.BuildEngine.Messages, message => message.Message.Contains("Path-shaped assembly"));
        }

        [Fact]
        public void CacheKeyAllowsRuntimeIgnoreSubstitutionsArgument()
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            test.Task.ExtraArgs = "--ignore-link-attributes true --ignore-substitutions true";

            Assert.True(test.Task.TryGetCacheKey(host, out string withIgnore));

            test.Task.ExtraArgs = "--ignore-link-attributes true --ignore-substitutions false";

            Assert.True(test.Task.TryGetCacheKey(host, out string withoutIgnore));
            Assert.NotEqual(withIgnore, withoutIgnore);
        }

        [Fact]
        public void CacheKeyAllowsRuntimeFeatureArgument()
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            test.Task.ExtraArgs = "--ignore-link-attributes true --feature Feature.Switch false";

            Assert.True(test.Task.TryGetCacheKey(host, out string disabled));

            test.Task.ExtraArgs = "--ignore-link-attributes true --feature Feature.Switch true";

            Assert.True(test.Task.TryGetCacheKey(host, out string enabled));
            Assert.NotEqual(disabled, enabled);
        }

        [Theory]
        [InlineData("--ignore-link-attributes false")]
        [InlineData("--help")]
        [InlineData("--link-attributes attributes.xml")]
        [InlineData("--ignore-link-attributes true --help")]
        [InlineData("--ignore-link-attributes true --link-attributes")]
        [InlineData("--ignore-link-attributes true --link-attributes \"\"")]
        [InlineData("--ignore-link-attributes true --link-attributes \"unterminated")]
        [InlineData("--ignore-link-attributes true --substitutions")]
        [InlineData("--ignore-link-attributes true -d")]
        [InlineData("--ignore-link-attributes true -d \"\"")]
        [InlineData("--ignore-link-attributes true -d \"unterminated")]
        [InlineData("--ignore-link-attributes true --ignore-substitutions")]
        [InlineData("--ignore-link-attributes true --ignore-substitutions maybe")]
        [InlineData("--ignore-link-attributes true --feature")]
        [InlineData("--ignore-link-attributes true --feature \"\" true")]
        [InlineData("--ignore-link-attributes true --feature TestFeature")]
        [InlineData("--ignore-link-attributes true --feature TestFeature maybe")]
        public void CacheKeyBypassesUnsupportedExtraArgs(string extraArgs)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            test.Task.ExtraArgs = extraArgs;

            Assert.False(test.Task.TryGetCacheKey(host, out string key));
            Assert.Empty(key);
            Assert.Contains(test.BuildEngine.Messages, message =>
                message.Message.StartsWith("ILLink cache bypassed: extra arguments are not supported."));
        }

        [Theory]
        [InlineData("--link-attributes")]
        [InlineData("--substitutions")]
        public void CacheKeyBypassesMissingRuntimeXmlFile(string option)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string missing = Path.Combine(test.Root, "missing link attributes.xml");
            test.Task.ExtraArgs = $"--ignore-link-attributes true {option} \"{missing}\"";

            Assert.False(test.Task.TryGetCacheKey(host, out string key));
            Assert.Empty(key);
            Assert.Contains(test.BuildEngine.Messages, message =>
                message.Message.StartsWith("ILLink cache bypassed: input identity could not be computed:"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("1.0.0+test")]
        public void CacheKeyUsesLinkerContents(string informationalVersion)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            Guid mvid = Guid.NewGuid();
            WriteTestAssembly(test.Task.ILLinkPath, informationalVersion, mvid);
            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            byte[] originalImage = File.ReadAllBytes(test.Task.ILLinkPath);

            WriteTestAssembly(test.Task.ILLinkPath, "1.0.0+changed", mvid);
            Assert.NotEqual(originalImage, File.ReadAllBytes(test.Task.ILLinkPath));
            Assert.True(test.Task.TryGetCacheKey(host, out string sameMvid));
            Assert.NotEqual(original, sameMvid);

            WriteTestAssembly(test.Task.ILLinkPath, "1.0.0+changed", Guid.NewGuid());
            Assert.True(test.Task.TryGetCacheKey(host, out string changedMvid));
            Assert.NotEqual(sameMvid, changedMvid);

            byte[] image = File.ReadAllBytes(test.Task.ILLinkPath);
            DateTime timestamp = File.GetLastWriteTimeUtc(test.Task.ILLinkPath);
            image[image.Length - 1] ^= 1;
            File.WriteAllBytes(test.Task.ILLinkPath, image);
            File.SetLastWriteTimeUtc(test.Task.ILLinkPath, timestamp);
            Assert.True(test.Task.TryGetCacheKey(host, out string sameLengthAndTimestamp));
            Assert.NotEqual(changedMvid, sameLengthAndTimestamp);

            File.SetLastWriteTimeUtc(test.Task.ILLinkPath, timestamp.AddSeconds(1));
            Assert.True(test.Task.TryGetCacheKey(host, out string timestampOnly));
            Assert.Equal(sameLengthAndTimestamp, timestampOnly);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CacheKeyHashesLinkerWithoutMvid(bool hasMetadata)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            if (hasMetadata)
                WriteTestAssembly(test.Task.ILLinkPath, mvid: Guid.Empty);
            else
                WriteMetadataLessPE(test.Task.ILLinkPath);

            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            File.AppendAllText(test.Task.ILLinkPath, "changed");
            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.NotEqual(original, changed);
        }

        [Theory]
        [InlineData("Mono.Cecil.dll")]
        [InlineData("illink.runtimeconfig.json")]
        [InlineData("illink.deps.json")]
        [InlineData("unrelated/generated.xml")]
        public void CacheKeyIgnoresToolDirectoryFiles(string relativePath)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            Assert.True(test.Task.TryGetCacheKey(host, out string original));

            string file = Path.Combine(Path.GetDirectoryName(test.Task.ILLinkPath), relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "tool directory contents");
            Assert.True(test.Task.TryGetCacheKey(host, out string added));
            Assert.Equal(original, added);

            File.WriteAllText(file, "changed tool directory contents");
            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.Equal(original, changed);

            File.Delete(file);
            Assert.True(test.Task.TryGetCacheKey(host, out string removed));
            Assert.Equal(original, removed);
        }

        [Theory]
        [InlineData("inputs/Input.dll.config")]
        [InlineData("inputs/fr/Input.resources.dll")]
        [InlineData("inputs/Reference.pdb")]
        public void CacheKeyTracksOptionalFilePresence(string relativePath)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            test.Task.RemoveSymbols = true;
            Assert.True(test.Task.TryGetCacheKey(host, out string original));

            string file = Path.Combine(test.Root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "sidecar");
            Assert.True(test.Task.TryGetCacheKey(host, out string added));
            Assert.NotEqual(original, added);

            File.AppendAllText(file, "changed");
            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.NotEqual(added, changed);

            File.Delete(file);
            Assert.True(test.Task.TryGetCacheKey(host, out string removed));
            Assert.Equal(original, removed);
        }

        [Theory]
        [InlineData("argument", true)]
        [InlineData("metadata", true)]
        [InlineData("output", true)]
        [InlineData("input-path", true)]
        [InlineData("stdout-importance", false)]
        [InlineData("stderr-importance", false)]
        [InlineData("stderr-as-error", false)]
        public void CacheKeyTracksInvocation(string change, bool affectsKey)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            switch (change)
            {
                case "argument":
                    test.Task.NoWarn = "2026";
                    break;
                case "metadata":
                    test.Task.AssemblyPaths[0].SetMetadata("TrimMode", "copy");
                    break;
                case "output":
                    test.Task.OutputDirectory = new TaskItem(test.Output + "-other");
                    break;
                case "input-path":
                    string newPath = Path.Combine(test.Root, "Input.dll");
                    File.Copy(test.Task.AssemblyPaths[0].ItemSpec, newPath);
                    test.Task.AssemblyPaths[0] = new TaskItem(newPath);
                    break;
                case "stdout-importance":
                    test.Task.StandardOutputImportance = "High";
                    break;
                case "stderr-importance":
                    test.Task.StandardErrorImportance = "Low";
                    break;
                case "stderr-as-error":
                    test.Task.LogStandardErrorAsError = true;
                    break;
            }

            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.Equal(affectsKey, original != changed);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CacheKeyDoesNotPreflightAssemblyFiles(bool containsMetadata)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string input = test.Task.AssemblyPaths[0].ItemSpec;
            string externalFile;
            if (containsMetadata)
            {
                externalFile = Path.Combine(Path.GetDirectoryName(input), "secondary.netmodule");
                using var module = Mono.Cecil.ModuleDefinition.CreateModule("secondary.netmodule", Mono.Cecil.ModuleKind.NetModule);
                module.Write(externalFile);
                var metadata = new MetadataBuilder();
                metadata.AddModule(0, metadata.GetOrAddString("Input.dll"), metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
                metadata.AddAssembly(metadata.GetOrAddString("Input"), new Version(1, 0), default, default, 0, AssemblyHashAlgorithm.Sha256);
                metadata.AddAssemblyFile(metadata.GetOrAddString("secondary.netmodule"), default, containsMetadata: true);
                var pe = new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), new BlobBuilder());
                var image = new BlobBuilder();
                pe.Serialize(image);
                File.WriteAllBytes(input, image.ToArray());
            }
            else
            {
                externalFile = Path.Combine(Path.GetDirectoryName(input), "linked.resources");
                File.WriteAllText(externalFile, "resource contents");
                using var assembly = Mono.Cecil.AssemblyDefinition.CreateAssembly(
                    new Mono.Cecil.AssemblyNameDefinition("Input", new Version(1, 0)), "Input.dll", Mono.Cecil.ModuleKind.Dll);
                assembly.MainModule.Resources.Add(new Mono.Cecil.LinkedResource(
                    "linked", Mono.Cecil.ManifestResourceAttributes.Public, externalFile));
                assembly.Write(input);
            }

            Assert.True(File.Exists(externalFile));
            Assert.True(test.Task.TryGetCacheKey(host, out _));
            Assert.DoesNotContain(test.BuildEngine.Messages, message =>
                message.Message.Contains("Additional modules and linked resources"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CacheKeyTracksRenamedAssemblies(bool reference)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            ITaskItem item = reference ? test.Task.ReferenceAssemblyPaths[0] : test.Task.AssemblyPaths[0];
            string renamed = Path.Combine(test.Root, "Renamed.dll");
            File.Copy(item.ItemSpec, renamed);
            item.ItemSpec = renamed;
            Assert.True(test.Task.TryGetCacheKey(host, out string changedPath));
            Assert.NotEqual(original, changedPath);

            WriteTestAssembly(renamed);
            Assert.True(test.Task.TryGetCacheKey(host, out string changedContents));
            Assert.NotEqual(changedPath, changedContents);
        }

        [Theory]
        [InlineData("host/fxr")]
        [InlineData("shared")]
        public void CacheKeyIgnoresHostDirectories(string relativePath)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            string directory = Path.Combine(test.Root, "host", relativePath);
            Directory.CreateDirectory(Path.Combine(directory, "another-version"));
            Assert.True(test.Task.TryGetCacheKey(host, out string addedDirectory));
            Assert.Equal(original, addedDirectory);

            string file = Path.Combine(directory, "another-version", "runtime");
            File.WriteAllText(file, "runtime contents");
            Assert.True(test.Task.TryGetCacheKey(host, out string addedFile));
            Assert.Equal(original, addedFile);

            File.WriteAllText(file, "changed runtime contents");
            Assert.True(test.Task.TryGetCacheKey(host, out string changedFile));
            Assert.Equal(original, changedFile);

            Directory.Delete(directory, recursive: true);
            Assert.True(test.Task.TryGetCacheKey(host, out string removedDirectory));
            Assert.Equal(original, removedDirectory);
        }

        [Theory]
        [InlineData("custom-step")]
        [InlineData("custom-data")]
        [InlineData("dump-dependencies")]
        [InlineData("dependencies-format")]
        [InlineData("environment")]
        [InlineData("missing-input")]
        [InlineData("invalid-assembly")]
        [InlineData("metadata-less-assembly")]
        [InlineData("metadata-less-reference")]
        [InlineData("missing-linker")]
        public void CacheKeyBypassesUnsupportedInputs(string reason)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            switch (reason)
            {
                case "custom-step":
                    test.Task.CustomSteps = new ITaskItem[]
                    {
                        new TaskItem("step.dll", new Dictionary<string, string> { { "Type", "Step" } })
                    };
                    break;
                case "custom-data":
                    test.Task.CustomData = new ITaskItem[]
                    {
                        new TaskItem("data", new Dictionary<string, string> { { "Value", "input" } })
                    };
                    break;
                case "dump-dependencies":
                    test.Task.DumpDependencies = true;
                    break;
                case "dependencies-format":
                    test.Task.DependenciesFileFormat = "xml";
                    break;
                case "environment":
                    test.Task.EnvironmentVariables = new[] { "CUSTOM_SETTING=value" };
                    break;
                case "missing-input":
                    File.Delete(test.Task.AssemblyPaths[0].ItemSpec);
                    break;
                case "invalid-assembly":
                    File.WriteAllText(test.Task.AssemblyPaths[0].ItemSpec, "invalid");
                    break;
                case "metadata-less-assembly":
                    WriteMetadataLessPE(test.Task.AssemblyPaths[0].ItemSpec);
                    break;
                case "metadata-less-reference":
                    WriteMetadataLessPE(test.Task.ReferenceAssemblyPaths[0].ItemSpec);
                    break;
                case "missing-linker":
                    File.Delete(test.Task.ILLinkPath);
                    break;
            }

            Assert.False(test.Task.TryGetCacheKey(host, out string key));
            Assert.Empty(key);
            Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache bypassed:"));
        }

        [Theory]
        [InlineData("linker")]
        [InlineData("host")]
        public void CacheKeyBypassesMissingToolFiles(string tool)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string path = tool == "linker" ? test.Task.ILLinkPath : host;
            byte[] contents = File.ReadAllBytes(path);
            Assert.True(test.Task.TryGetCacheKey(host, out string original));

            File.Delete(path);
            Assert.False(test.Task.TryGetCacheKey(host, out string missing));
            Assert.Empty(missing);

            File.WriteAllBytes(path, contents);
            Assert.True(test.Task.TryGetCacheKey(host, out string restored));
            Assert.Equal(original, restored);
        }

        [Theory]
        [MemberData(nameof(HostPathNames))]
        public void CacheKeyTracksHostPathsWithoutArgumentEscaping(string name)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string selectedHost = Path.Combine(test.Root, name);
            File.Copy(host, selectedHost);

            Assert.True(test.Task.TryGetCacheKey(selectedHost, out string original));
            Assert.Contains(selectedHost, test.Task.CacheDescription.Inputs.Files);
            File.AppendAllText(selectedHost, "changed");
            Assert.True(test.Task.TryGetCacheKey(selectedHost, out string changed));
            Assert.NotEqual(original, changed);
        }

        public static IEnumerable<object[]> HostPathNames() =>
            new[] { "host with spaces", "host\"name", "host\\name" }
                .Where(name => name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                .Select(name => new object[] { name });

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TaskLinksWithUnusedMetadataLessReference(bool enableCache)
        {
            RemoteExecutor.Invoke(static enabled =>
            {
                using var test = new OutputDirectoryTest();
                string input = Path.Combine(test.Root, "Input.dll");
                string reference = Path.Combine(test.Root, "Native.dll");
                WriteTestAssembly(input);
                WriteMetadataLessPE(reference);
                var task = test.Task;
                task.AssemblyPaths = new ITaskItem[] { new TaskItem(input, new Dictionary<string, string> { { "TrimMode", "copy" } }) };
                task.RootAssemblyNames = new ITaskItem[] { new TaskItem("Input") };
                task.ReferenceAssemblyPaths = new ITaskItem[] { new TaskItem(reference) };
                task.ExtraArgs = null;
                string cacheDirectory = Path.Combine(test.Root, "cache");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", enabled);
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);

                Directory.CreateDirectory(test.Output);
                string stale = Path.Combine(test.Output, "stale.txt");
                File.WriteAllText(stale, "remove before linking");

                Assert.True(task.Execute(), string.Join(Environment.NewLine, task.Messages.Select(message => message.Line)));
                Assert.Empty(test.BuildEngine.Errors);
                Assert.False(File.Exists(stale));
                Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(Path.Combine(test.Output, "Input.dll")));
                Assert.False(Directory.Exists(cacheDirectory));
                if (bool.Parse(enabled))
                {
                    Assert.Contains(test.BuildEngine.Messages, message =>
                        message.Message.StartsWith("ILLink cache bypassed: input identity could not be computed:") &&
                        message.Message.Contains("no managed metadata"));
                }
                else
                {
                    Assert.DoesNotContain(test.BuildEngine.Messages, message =>
                        message.Message.StartsWith("ILLink caching is disabled") ||
                        message.Message.StartsWith("ILLink cache bypassed:"));
                }
            }, enableCache.ToString()).Dispose();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TaskCachesAndInvalidatesOutputs(bool corruptEntry)
        {
            RemoteExecutor.Invoke(static corrupt =>
            {
                bool corruptEntry = bool.Parse(corrupt);
                using var test = new OutputDirectoryTest();
                string input = Path.Combine(test.Root, "Input.dll");
                WriteTestAssembly(input);
                var task = test.Task;
                task.AssemblyPaths = new ITaskItem[] { new TaskItem(input, new Dictionary<string, string> { { "TrimMode", "copy" } }) };
                task.RootAssemblyNames = new ITaskItem[] { new TaskItem("Input") };
                task.ExtraArgs = null;
                string cacheDirectory = Path.Combine(test.Root, "cache");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "true");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);

                Assert.True(task.Execute());
                Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache stored:"));
                string entry = Assert.Single(Directory.GetDirectories(Path.Combine(cacheDirectory, InvocationCacheEntry.VersionDirectory)));
                string stale = Path.Combine(test.Output, "stale.txt");
                File.WriteAllText(stale, "not part of the cached directory");
                File.Delete(Path.Combine(test.Output, "Input.dll"));
                test.BuildEngine.Messages.Clear();

                Assert.True(task.Execute());
                Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache hit:"));
                Assert.False(File.Exists(stale));
                Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(Path.Combine(test.Output, "Input.dll")));

                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "false");
                test.BuildEngine.Messages.Clear();
                File.Delete(Path.Combine(test.Output, "Input.dll"));
                Assert.True(task.Execute());
                Assert.DoesNotContain(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache"));
                Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(Path.Combine(test.Output, "Input.dll")));
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "true");

                if (corruptEntry)
                    File.WriteAllText(Path.Combine(entry, "outputs", "Input.dll"), "corrupt");
                else
                    File.AppendAllText(input, "changed");
                File.WriteAllText(stale, "remove before fallback execution");
                test.BuildEngine.Messages.Clear();

                Assert.True(task.Execute());
                Assert.DoesNotContain(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache hit:"));
                Assert.Contains(test.BuildEngine.Messages, message =>
                    message.Message.StartsWith(corruptEntry ? "ILLink cache restore failed" : "ILLink cache miss:"));
                Assert.False(File.Exists(stale));
                Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(Path.Combine(test.Output, "Input.dll")));
                Assert.Equal(corruptEntry ? 1 : 2, Directory.GetDirectories(Path.Combine(cacheDirectory, InvocationCacheEntry.VersionDirectory)).Length);
            }, corruptEntry.ToString()).Dispose();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CacheKeySharesEquivalentRootsAndKeepsArgumentOrder(bool disjointRoots)
        {
            using var first = new OutputDirectoryTest();
            using var second = new OutputDirectoryTest();
            using var firstSearch = new OutputDirectoryTest();
            using var secondSearch = new OutputDirectoryTest();
            string firstHost = PrepareCacheKeyTest(first);
            string secondHost = PrepareCacheKeyTest(second);
            foreach (string file in Directory.GetFiles(first.Root, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(first.Root, file);
                string destination = Path.Combine(second.Root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(file, destination, overwrite: true);
            }
            foreach (var (test, search) in new[] { (first, firstSearch), (second, secondSearch) })
            {
                string searchRoot = disjointRoots ? search.Root : test.Root;
                if (disjointRoots)
                {
                    test.Task.SourceRoots = test.Task.SourceRoots.Append(
                        new TaskItem(searchRoot, new Dictionary<string, string> { { "MappedPath", "/_1/" } })).ToArray();
                }
                Directory.CreateDirectory(Path.Combine(searchRoot, "first search"));
                Directory.CreateDirectory(Path.Combine(searchRoot, "second search"));
                test.Task.ExtraArgs = $"--ignore-link-attributes true --feature TestFeature true --substitutions \"{test.Root}/roots.xml\" -d \"{searchRoot}/first search\" --ignore-substitutions false -d \"{searchRoot}/second search\" --feature TestFeature false";
            }
            Assert.NotEqual(first.Task.GetResponseFileCommands(), second.Task.GetResponseFileCommands());
            Assert.True(first.Task.TryGetCacheKey(firstHost, out string firstKey));
            Assert.True(second.Task.TryGetCacheKey(secondHost, out string secondKey));
            Assert.Equal(firstKey, secondKey);
            Assert.NotNull(first.Task.CacheInvocation);
            Assert.NotNull(second.Task.CacheInvocation);

            string secondSearchRoot = disjointRoots ? secondSearch.Root : second.Root;
            second.Task.ExtraArgs = $"--ignore-link-attributes true --feature TestFeature true --substitutions \"{second.Root}/roots.xml\" -d \"{secondSearchRoot}/second search\" --ignore-substitutions false -d \"{secondSearchRoot}/first search\" --feature TestFeature false";
            Assert.True(second.Task.TryGetCacheKey(secondHost, out string reordered));
            Assert.NotEqual(firstKey, reordered);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void CacheInvocationPreservesPathsAndCallerWorkingDirectory(bool relativeInputs, bool externalReference)
        {
            RemoteExecutor.Invoke(static (relative, external) =>
            {
                using var test = new OutputDirectoryTest();
                using var outside = new OutputDirectoryTest();
                string host = PrepareCacheKeyTest(test);
                string originalDirectory = Environment.CurrentDirectory;
                string caller = Path.Combine(test.Root, "caller with spaces");
                Directory.CreateDirectory(caller);
                try
                {
                    Environment.CurrentDirectory = caller;
                    if (bool.Parse(external))
                    {
                        string reference = Path.Combine(outside.Root, "Reference.dll");
                        File.Copy(test.Task.ReferenceAssemblyPaths[0].ItemSpec, reference);
                        test.Task.ReferenceAssemblyPaths[0].ItemSpec = reference;
                    }
                    string xml = Path.Combine(test.Root, "roots.xml");
                    string directory = test.Root;
                    if (bool.Parse(relative))
                    {
                        foreach (ITaskItem item in test.Task.AssemblyPaths.Concat(test.Task.ReferenceAssemblyPaths)
                            .Concat(test.Task.RootDescriptorFiles).Append(test.Task.OutputDirectory))
                            item.ItemSpec = Path.GetRelativePath(caller, item.ItemSpec);
                        test.Task.ILLinkPath = Path.GetRelativePath(caller, test.Task.ILLinkPath);
                        xml = Path.GetRelativePath(caller, xml);
                        directory = "..";
                    }
                    test.Task.ExtraArgs = $"--ignore-link-attributes true --substitutions \"{xml}\" -d \"{directory}\"";
                    string originalResponse = test.Task.GetResponseFileCommands();
                    Assert.True(test.Task.TryGetCacheKey(host, out string key));
                    Assert.NotNull(test.Task.CacheInvocation);
                    var invocation = test.Task.CacheInvocation.Value;
                    Assert.Equal(caller, invocation.WorkingDirectory);
                    Assert.Equal($" \"{test.Task.ILLinkPath}\"", invocation.CommandLine);
                    var arguments = new Queue<string>();
                    using var response = new StringReader(invocation.ResponseFile);
                    Mono.Linker.Driver.ParseResponseFile(response, arguments);
                    Assert.Contains(test.Task.AssemblyPaths[0].ItemSpec, arguments);
                    Assert.Contains(test.Task.ReferenceAssemblyPaths[0].ItemSpec, arguments);
                    Assert.Equal(2, arguments.Count(argument => argument == xml));
                    Assert.Contains(directory, arguments);
                    Assert.Equal(test.Task.OutputDirectory.ItemSpec.TrimEnd('\\'), arguments.Last());
                    Assert.Equal(originalResponse, test.Task.GetResponseFileCommands());
                    Assert.Equal(caller, test.Task.WorkingDirectory);

                    test.Task.AssemblyPaths[0].ItemSpec = Path.Combine(test.Root, "inputs", ".", "..", "inputs", "Input.dll");
                    Assert.True(test.Task.TryGetCacheKey(host, out string equivalent));
                    Assert.Equal(key, equivalent);

                    foreach (ITaskItem item in test.Task.AssemblyPaths.Concat(test.Task.ReferenceAssemblyPaths)
                        .Concat(test.Task.RootDescriptorFiles).Append(test.Task.OutputDirectory))
                        item.ItemSpec = Path.GetFullPath(item.ItemSpec);
                    test.Task.ILLinkPath = Path.GetFullPath(test.Task.ILLinkPath);
                    test.Task.ExtraArgs = $"--ignore-link-attributes true --substitutions \"{Path.Combine(test.Root, "roots.xml")}\" -d \"{test.Root}\"";
                    Environment.CurrentDirectory = outside.Root;
                    Assert.True(test.Task.TryGetCacheKey(host, out string otherCaller));
                    Assert.Equal(key, otherCaller);
                    Assert.Equal(outside.Root, test.Task.CacheInvocation.Value.WorkingDirectory);

                    test.Task.ExtraArgs += " --help";
                    Assert.False(test.Task.TryGetCacheKey(host, out _));
                    Assert.Null(test.Task.CacheInvocation);
                }
                finally
                {
                    Environment.CurrentDirectory = originalDirectory;
                }
            }, relativeInputs.ToString(), externalReference.ToString()).Dispose();
        }

        [Fact]
        public void CacheInvocationKeepsOriginalExecutionForDisjointRoots()
        {
            using var test = new OutputDirectoryTest();
            using var second = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            test.Task.SourceRoots = new[]
            {
                test.Task.SourceRoots[0],
                new TaskItem(second.Root, new Dictionary<string, string> { { "MappedPath", "/_1/" } })
            };
            Assert.True(test.Task.TryGetCacheKey(host, out _));
            Assert.NotNull(test.Task.CacheInvocation);
            Assert.Equal(Environment.CurrentDirectory, test.Task.CacheInvocation.Value.WorkingDirectory);
            Assert.Contains(test.Root, test.Task.CacheInvocation.Value.ResponseFile);
        }

        [Theory]
        [InlineData("missing")]
        [InlineData("relative")]
        [InlineData("physical-mapped-path")]
        [InlineData("missing-mapped-path")]
        [InlineData("escaping-mapped-path")]
        [InlineData("duplicate-physical")]
        [InlineData("duplicate-logical")]
        [InlineData("overlapping-logical")]
        [InlineData("inconsistent-nested")]
        public void CacheKeyUsesPhysicalPathsWithoutUsableSourceRoots(string reason)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            Assert.True(test.Task.TryGetCacheKey(host, out string logical));
            ITaskItem[] roots = test.Task.SourceRoots;
            test.Task.SourceRoots = null;
            Assert.True(test.Task.TryGetCacheKey(host, out string physical));
            Assert.NotEqual(logical, physical);
            test.Task.SourceRoots = roots;
            ITaskItem root = test.Task.SourceRoots[0];
            switch (reason)
            {
                case "missing":
                    test.Task.SourceRoots = null;
                    break;
                case "relative":
                    root.ItemSpec = "relative";
                    break;
                case "physical-mapped-path":
                    root.SetMetadata("MappedPath", test.Root + "/");
                    break;
                case "missing-mapped-path":
                    root.RemoveMetadata("MappedPath");
                    break;
                case "escaping-mapped-path":
                    root.SetMetadata("MappedPath", "/_/../other/");
                    break;
                case "duplicate-physical":
                    test.Task.SourceRoots = new[] { root, new TaskItem(root) };
                    break;
                case "duplicate-logical":
                    test.Task.SourceRoots = new[] { root, new TaskItem(test.Root + "-other", new Dictionary<string, string> { { "MappedPath", "/_/" } }) };
                    break;
                case "overlapping-logical":
                    test.Task.SourceRoots = new[] { root, new TaskItem(test.Root + "-other", new Dictionary<string, string> { { "MappedPath", "/_/inputs/" } }) };
                    break;
                case "inconsistent-nested":
                    test.Task.SourceRoots = new[] { root, new TaskItem(Path.Combine(test.Root, "inputs"), new Dictionary<string, string> { { "MappedPath", "/_/other/" } }) };
                    break;
            }
            Assert.True(test.Task.TryGetCacheKey(host, out string key));
            Assert.Equal(physical, key);
            Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache key is path-dependent:"));
            Assert.DoesNotContain(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache bypassed:"));
        }

        [Theory]
        [InlineData("/_/inputs/", true)]
        [InlineData("/_1/", false)]
        public void CacheKeySupportsNestedSourceRoots(string mappedPath, bool preservesIdentity)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            test.Task.SourceRoots = new[]
            {
                test.Task.SourceRoots[0],
                new TaskItem(Path.Combine(test.Root, "inputs"), new Dictionary<string, string> { { "MappedPath", mappedPath } })
            };
            Assert.True(test.Task.TryGetCacheKey(host, out string nested));
            Assert.Equal(preservesIdentity, original == nested);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SourceRootIdentitiesPreserveNestedAndDisjointLayouts(bool nested)
        {
            using var first = new OutputDirectoryTest();
            using var second = new OutputDirectoryTest();
            string otherRoot = nested ? Path.Combine(first.Root, "nested") : second.Root;
            var paths = new SourceRootPathMap(new[]
            {
                new TaskItem(first.Root, new Dictionary<string, string> { { "MappedPath", "/_/" } }),
                new TaskItem(otherRoot, new Dictionary<string, string> { { "MappedPath", nested ? "/_/nested/" : "/_1/" } })
            });
            foreach (var (path, identity) in new[]
            {
                (first.Root, "mapped:/_/"),
                (Path.Combine(first.Root, "inputs", "a file.dll"), "mapped:/_/inputs/a file.dll"),
                (otherRoot, nested ? "mapped:/_/nested/" : "mapped:/_1/"),
                (Path.Combine(otherRoot, "output", "a file.dll"), nested ? "mapped:/_/nested/output/a file.dll" : "mapped:/_1/output/a file.dll"),
                (Path.Combine(first.Root + "-outside", "external.dll"), "absolute:" + Path.Combine(first.Root + "-outside", "external.dll"))
            })
            {
                Assert.Equal(identity, paths.Map(path));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CacheKeyKeepsUnmappedExternalPaths(bool adjacentPrefix)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string mappedRoot = Path.Combine(test.Root, "input");
            Directory.CreateDirectory(mappedRoot);
            test.Task.SourceRoots = new[] { new TaskItem(mappedRoot, new Dictionary<string, string> { { "MappedPath", "/_/" } }) };
            string external = Path.Combine(test.Root, adjacentPrefix ? "input-other" : "external");
            Directory.CreateDirectory(external);
            string input = test.Task.AssemblyPaths[0].ItemSpec;
            string moved = Path.Combine(external, Path.GetFileName(input));
            File.Copy(input, moved);
            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            test.Task.AssemblyPaths[0].ItemSpec = moved;
            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.NotEqual(original, changed);
        }

        [Theory]
        [InlineData(true, false, "/_/src/Input.cs", false, true)]
        [InlineData(false, true, "/_/src/Input.cs", false, true)]
        [InlineData(false, false, "/_/src/Input.cs", false, false)]
        [InlineData(false, false, null, false, true)]
        [InlineData(true, false, "/_/src/Input.cs", true, true)]
        [InlineData(false, true, "/_/src/Input.cs", true, true)]
        [InlineData(false, false, "/_/src/Input.cs", true, false)]
        [InlineData(true, true, "src/Input.cs", false, true)]
        [InlineData(false, true, "/physical/root/Input.cs", false, true)]
        [InlineData(false, true, "C:\\physical\\root\\Input.cs", false, true)]
        [InlineData(false, true, "../Input.cs", false, true)]
        [InlineData(false, true, "/_/../Input.cs", false, true)]
        public void CacheKeyRequiresPreservedSymbolPathsToShareSymbolEmission(bool removeSymbols, bool preserveSymbols, string document, bool embeddedSymbols, bool sharesAcrossRoots)
        {
            using var first = new OutputDirectoryTest();
            using var second = new OutputDirectoryTest();
            string firstHost = PrepareCacheKeyTest(first);
            string secondHost = PrepareCacheKeyTest(second);
            if (document is not null)
                WriteSymbolAssembly(first.Task.AssemblyPaths[0].ItemSpec, document, embeddedSymbols: embeddedSymbols);
            foreach (string file in Directory.GetFiles(first.Root, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(first.Root, file);
                string destination = Path.Combine(second.Root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(file, destination, overwrite: true);
            }
            foreach (OutputDirectoryTest test in new[] { first, second })
            {
                test.Task.RemoveSymbols = removeSymbols;
                test.Task.PreserveSymbolPaths = preserveSymbols;
            }
            Assert.True(first.Task.TryGetCacheKey(firstHost, out string firstKey));
            Assert.True(first.Task.TryGetCacheKey(firstHost, out string firstRepeatKey));
            Assert.True(second.Task.TryGetCacheKey(secondHost, out string secondKey));
            Assert.Equal(64, firstKey.Length);
            Assert.Equal(firstKey, firstRepeatKey);
            Assert.Equal(sharesAcrossRoots, firstKey == secondKey);
            if (!sharesAcrossRoots)
            {
                Assert.Contains(first.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache key is path-dependent:"));
                Assert.DoesNotContain(first.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache bypassed:"));
            }
        }

        [Theory]
        [InlineData("pdb", true)]
        [InlineData("pdb", false)]
        [InlineData("mdb", true)]
        [InlineData("mdb", false)]
        [InlineData("physical-codeview", true)]
        [InlineData("physical-codeview", false)]
        [InlineData("physical-document", true)]
        [InlineData("physical-document", false)]
        public void CacheKeyChecksSymbolFormatsOnlyForEmission(string kind, bool removeSymbols)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            test.Task.RemoveSymbols = removeSymbols;
            test.Task.PreserveSymbolPaths = true;
            string input = test.Task.AssemblyPaths[0].ItemSpec;
            switch (kind)
            {
                case "pdb":
                    File.WriteAllText(Path.ChangeExtension(input, ".pdb"), "invalid portable PDB");
                    break;
                case "mdb":
                    File.WriteAllText(input + ".mdb", "MDB symbols");
                    break;
                case "physical-codeview":
                    WriteSymbolAssembly(input, "/_/src/Input.cs", physicalCodeView: true);
                    break;
                case "physical-document":
                    WriteSymbolAssembly(input, test.Root + "/src/Input.cs");
                    break;
            }
            bool eligible = removeSymbols || kind is not ("pdb" or "mdb");
            Assert.Equal(eligible, test.Task.TryGetCacheKey(host, out string key));
            Assert.Equal(eligible ? 64 : 0, key.Length);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TaskCachesCopiedAssembliesWithPhysicalSymbolPaths(bool cacheEnabled)
        {
            RemoteExecutor.Invoke(static value =>
            {
                using var test = new OutputDirectoryTest();
                string input = Path.Combine(test.Root, "Input.dll");
                WriteSymbolAssembly(input, test.Root + "/src/Input.cs", physicalCodeView: true);
                test.Task.AssemblyPaths = new ITaskItem[] { new TaskItem(input, new Dictionary<string, string> { { "TrimMode", "copy" } }) };
                test.Task.RootAssemblyNames = new ITaskItem[] { new TaskItem("Input") };
                test.Task.RemoveSymbols = true;
                test.Task.ExtraArgs = null;
                string cacheDirectory = Path.Combine(test.Root, "cache");
                bool cacheEnabled = bool.Parse(value);
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", cacheEnabled.ToString());
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);

                Assert.True(test.Task.Execute());
                if (cacheEnabled)
                {
                    Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache stored:"));
                    Assert.True(test.Task.Execute());
                    Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache hit:"));
                }
                Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(Path.Combine(test.Output, "Input.dll")));
                Assert.Equal(cacheEnabled, Directory.Exists(cacheDirectory));
                Assert.Equal(Environment.CurrentDirectory, test.Task.WorkingDirectories.Last());
                Assert.Contains($"\"{input}\"", Assert.Single(test.Task.ResponseFiles));
            }, cacheEnabled.ToString()).Dispose();
        }

        [Theory]
        [InlineData(false, "physical")]
        [InlineData(false, "missing")]
        [InlineData(false, "duplicate")]
        [InlineData(false, "nested")]
        [InlineData(true, "physical")]
        [InlineData(true, "missing")]
        [InlineData(true, "duplicate")]
        [InlineData(true, "nested")]
        public void TaskCachesPathDependentlyWithoutDeterministicSourceMappings(bool cacheEnabled, string mapping)
        {
            RemoteExecutor.Invoke(static (enabled, mapping) =>
            {
                using var first = new OutputDirectoryTest();
                using var second = new OutputDirectoryTest();
                string cacheDirectory = Path.Combine(first.Root, "cache");
                bool cacheEnabled = bool.Parse(enabled);
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", enabled);
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);

                string original = Path.Combine(first.Root, "inputs", "Input.dll");
                Directory.CreateDirectory(Path.GetDirectoryName(original));
                WriteTestAssembly(original);
                Directory.CreateDirectory(Path.Combine(second.Root, "inputs"));
                File.Copy(original, Path.Combine(second.Root, "inputs", "Input.dll"));

                foreach (OutputDirectoryTest test in new[] { first, first, second })
                {
                    string inputDirectory = Path.Combine(test.Root, "inputs");
                    string input = Path.Combine(inputDirectory, "Input.dll");
                    test.Task.AssemblyPaths = new ITaskItem[] { new TaskItem(input, new Dictionary<string, string> { { "TrimMode", "copy" } }) };
                    test.Task.RootAssemblyNames = new ITaskItem[] { new TaskItem("Input") };
                    test.Task.ExtraArgs = null;
                    test.Task.SourceRoots = new ITaskItem[] { new TaskItem(test.Root, new Dictionary<string, string> { { "MappedPath", "/_/" } }) };
                    switch (mapping)
                    {
                        case "missing":
                            test.Task.SourceRoots[0].RemoveMetadata("MappedPath");
                            break;
                        case "physical":
                            test.Task.SourceRoots[0].SetMetadata("MappedPath", test.Root + Path.DirectorySeparatorChar);
                            break;
                        default:
                            test.Task.SourceRoots = test.Task.SourceRoots.Append(
                                new TaskItem(inputDirectory, new Dictionary<string, string>
                                {
                                    { "MappedPath", mapping == "duplicate" ? "/_/" : "/_/other/" }
                                })).ToArray();
                            break;
                    }
                    test.BuildEngine.Messages.Clear();

                    Assert.True(test.Task.Execute());
                    Assert.Equal(Environment.CurrentDirectory, test.Task.WorkingDirectories.Last());
                    Assert.Contains($"\"{input}\"", test.Task.ResponseFiles.Last());
                    Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(Path.Combine(test.Output, "Input.dll")));
                }
                Assert.Equal(cacheEnabled, Directory.Exists(cacheDirectory));
                if (cacheEnabled)
                {
                    Assert.Single(first.Task.ResponseFiles);
                    Assert.Contains(first.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache hit:"));
                    Assert.Single(second.Task.ResponseFiles);
                    Assert.Contains(second.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache stored:"));
                    Assert.Equal(2, Directory.GetDirectories(Path.Combine(cacheDirectory, "v1")).Length);
                }
            }, cacheEnabled.ToString(), mapping).Dispose();
        }

        [Theory]
        [InlineData("valid", false)]
        [InlineData("valid", true)]
        [InlineData("missing", false)]
        [InlineData("missing", true)]
        [InlineData("missing-directory", false)]
        [InlineData("missing-directory", true)]
        [InlineData("disjoint", false)]
        [InlineData("disjoint", true)]
        public void TaskInvocationDoesNotDependOnSourceRootsOrCaching(string reason, bool relativeInputs)
        {
            RemoteExecutor.Invoke(static (reason, relativeInputs) =>
            {
                using var test = new OutputDirectoryTest();
                using var other = new OutputDirectoryTest();
                string input = Path.Combine(test.Root, "Input.dll");
                WriteTestAssembly(input);
                test.Task.AssemblyPaths = new ITaskItem[] { new TaskItem(input, new Dictionary<string, string> { { "TrimMode", "copy" } }) };
                test.Task.RootAssemblyNames = new ITaskItem[] { new TaskItem("Input") };
                test.Task.ExtraArgs = null;
                switch (reason)
                {
                    case "missing":
                        test.Task.SourceRoots = null;
                        break;
                    case "missing-directory":
                        test.Task.SourceRoots[0].ItemSpec = Path.Combine(test.Root, "missing");
                        break;
                    case "disjoint":
                        test.Task.SourceRoots = test.Task.SourceRoots.Append(
                            new TaskItem(other.Root, new Dictionary<string, string> { { "MappedPath", "/_1/" } })).ToArray();
                        break;
                }
                if (bool.Parse(relativeInputs))
                {
                    test.Task.AssemblyPaths[0].ItemSpec = Path.GetRelativePath(Environment.CurrentDirectory, input);
                    test.Task.OutputDirectory.ItemSpec = Path.GetRelativePath(Environment.CurrentDirectory, test.Output);
                    test.Task.ILLinkPath = Path.GetRelativePath(Environment.CurrentDirectory, test.Task.ILLinkPath);
                }
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", Path.Combine(test.Root, "cache"));
                foreach (bool enabled in new[] { false, true })
                {
                    Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", enabled.ToString());
                    Assert.True(test.Task.Execute());
                    Assert.Equal(Environment.CurrentDirectory, test.Task.WorkingDirectories.Last());
                    Assert.Contains($"\"{test.Task.AssemblyPaths[0].ItemSpec}\"", test.Task.ResponseFiles.Last());
                    Assert.Contains($"\"{test.Task.OutputDirectory.ItemSpec.TrimEnd('\\')}\"", test.Task.ResponseFiles.Last());
                    Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(Path.Combine(test.Output, "Input.dll")));
                }
                Assert.Equal(test.Task.ResponseFiles[0], test.Task.ResponseFiles[1]);
                Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache stored:"));
            }, reason, relativeInputs.ToString()).Dispose();
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        [InlineData(true, true, true)]
        public void TaskSharesCacheAcrossRootsAndMatchesUncachedLink(bool symbols, bool physicalPaths, bool embeddedSymbols)
        {
            RemoteExecutor.Invoke(static (value, physical, embedded) =>
            {
                bool symbols = bool.Parse(value);
                bool physicalPaths = bool.Parse(physical);
                bool embeddedSymbols = bool.Parse(embedded);
                using var first = new OutputDirectoryTest();
                using var second = new OutputDirectoryTest();
                using var packageStorage = new OutputDirectoryTest();
                string input = Path.Combine(first.Root, "Fixture.dll");
                WriteSymbolAssembly(input, physicalPaths ? first.Root + "/src/Fixture.cs" : "/_/src/Fixture.cs",
                    physicalCodeView: physicalPaths, embeddedSymbols: embeddedSymbols);
                if (!symbols)
                    File.Delete(Path.ChangeExtension(input, ".pdb"));
                File.Copy(input, Path.Combine(second.Root, "Fixture.dll"));
                if (symbols && !embeddedSymbols)
                    File.Copy(Path.ChangeExtension(input, ".pdb"), Path.Combine(second.Root, "Fixture.pdb"));
                string cacheDirectory = Path.Combine(first.Root, "cache");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "true");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);
                string originalDirectory = Environment.CurrentDirectory;
                try
                {
                    foreach (var (test, packageDirectory) in new[]
                    {
                        (first, Path.Combine(packageStorage.Root, "first")),
                        (second, Path.Combine(packageStorage.Root, "second", "different", "depth"))
                    })
                    {
                        Directory.CreateDirectory(packageDirectory);
                        string reference = Path.Combine(packageDirectory, Path.GetFileName(typeof(object).Assembly.Location));
                        File.Copy(typeof(object).Assembly.Location, reference);
                        test.Task.SourceRoots = test.Task.SourceRoots.Append(
                            new TaskItem(packageDirectory, new Dictionary<string, string> { { "MappedPath", "/_1/" } })).ToArray();
                        test.Task.AssemblyPaths = new ITaskItem[] { new TaskItem(Path.Combine(test.Root, "Fixture.dll"), new Dictionary<string, string> { { "TrimMode", "link" } }) };
                        test.Task.RootAssemblyNames = new ITaskItem[] { new TaskItem("Fixture", new Dictionary<string, string> { { "RootMode", "library" } }) };
                        test.Task.ReferenceAssemblyPaths = new ITaskItem[] { new TaskItem(reference) };
                        test.Task.TrimMode = "skip";
                        test.Task.DefaultAction = "skip";
                        test.Task.RemoveSymbols = !symbols;
                        test.Task.PreserveSymbolPaths = symbols;
                        test.Task.ExtraArgs = null;
                        string caller = Path.Combine(test.Root, test == first ? "first caller" : "second caller");
                        Directory.CreateDirectory(caller);
                        Environment.CurrentDirectory = caller;
                        test.Task.ToolPath = Path.GetRelativePath(caller, test.Task.ToolPath);
                        Assert.True(test.Task.Execute(), string.Join(Environment.NewLine, test.Task.Messages.Select(message => message.Line)));
                        Assert.Equal(caller, Environment.CurrentDirectory);
                        Assert.Equal(caller, test.Task.WorkingDirectory);
                    }
                    string executedResponse = Assert.Single(first.Task.ResponseFiles);
                    Assert.Contains($"\"{Path.Combine(first.Root, "Fixture.dll")}\"", executedResponse);
                    Assert.Contains($"\"{first.Task.OutputDirectory.ItemSpec.TrimEnd('\\')}\"", executedResponse);
                    Assert.Empty(second.Task.ResponseFiles);
                    Assert.Contains(first.Task.WorkingDirectories, directory => directory == Path.Combine(first.Root, "first caller"));
                    Assert.Contains(first.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache stored:"));
                    Assert.Contains(second.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache hit:"));
                    Assert.Single(Directory.GetDirectories(Path.Combine(cacheDirectory, "v1")));
                    string[] outputs = Directory.GetFiles(second.Output).Select(Path.GetFileName).OrderBy(name => name).ToArray();
                    Assert.Equal(symbols && !embeddedSymbols ? new[] { "Fixture.dll", "Fixture.pdb" } : new[] { "Fixture.dll" }, outputs);
                    var restored = outputs.ToDictionary(name => name, name => File.ReadAllBytes(Path.Combine(second.Output, name)));
                    Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "false");
                    Assert.True(second.Task.Execute());
                    Assert.Equal(Path.Combine(second.Root, "second caller"), second.Task.WorkingDirectories.Last());
                    string uncachedResponse = Assert.Single(second.Task.ResponseFiles);
                    Assert.NotEqual(executedResponse, uncachedResponse);
                    Assert.Contains($"\"{Path.Combine(second.Root, "Fixture.dll")}\"", uncachedResponse);
                    foreach (string name in outputs)
                    {
                        Assert.Equal(File.ReadAllBytes(Path.Combine(first.Output, name)), restored[name]);
                        Assert.Equal(restored[name], File.ReadAllBytes(Path.Combine(second.Output, name)));
                    }
                }
                finally
                {
                    Environment.CurrentDirectory = originalDirectory;
                }
            }, symbols.ToString(), physicalPaths.ToString(), embeddedSymbols.ToString()).Dispose();
        }

        [Fact]
        public void CacheKeyTracksValidPortableSidecarContentsAndPresence()
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string input = test.Task.AssemblyPaths[0].ItemSpec;
            WriteSymbolAssembly(input, "/_/src/Input.cs");
            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            string pdb = Path.ChangeExtension(input, ".pdb");
            byte[] contents = File.ReadAllBytes(pdb);
            File.AppendAllText(pdb, "trailing bytes");
            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.NotEqual(original, changed);
            File.Delete(pdb);
            Assert.True(test.Task.TryGetCacheKey(host, out string missing));
            Assert.NotEqual(changed, missing);
            File.WriteAllBytes(pdb, contents);
            Assert.True(test.Task.TryGetCacheKey(host, out string restored));
            Assert.Equal(original, restored);
        }

        [Theory]
        [InlineData("assembly")]
        [InlineData("reference")]
        [InlineData("config-utf8")]
        [InlineData("config-utf16")]
        [InlineData("xml")]
        public void CacheKeyTracksPhysicalRootContents(string kind)
        {
            using var first = new OutputDirectoryTest();
            using var second = new OutputDirectoryTest();
            string firstHost = PrepareCacheKeyTest(first);
            string secondHost = PrepareCacheKeyTest(second);
            string input = first.Task.AssemblyPaths[0].ItemSpec;
            string path;
            switch (kind)
            {
                case "assembly":
                    path = input;
                    WriteTestAssembly(path, first.Root + "/src/Input.cs");
                    break;
                case "reference":
                    path = first.Task.ReferenceAssemblyPaths[0].ItemSpec;
                    WriteTestAssembly(path, first.Root + "/src/Input.cs");
                    break;
                case "xml":
                    path = first.Task.RootDescriptorFiles[0].ItemSpec;
                    File.WriteAllText(path, $"<linker><!-- {first.Root}/src/Input.cs --></linker>");
                    break;
                default:
                    path = input + ".config";
                    File.WriteAllText(path, first.Root + "/src/Input.cs",
                        kind == "config-utf16" ? Encoding.Unicode : Encoding.UTF8);
                    break;
            }
            foreach (string file in Directory.GetFiles(first.Root, "*", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(second.Root, Path.GetRelativePath(first.Root, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(file, destination, overwrite: true);
            }
            Assert.True(first.Task.TryGetCacheKey(firstHost, out string firstKey));
            Assert.True(second.Task.TryGetCacheKey(secondHost, out string secondKey));
            Assert.Equal(firstKey, secondKey);

            string secondPath = Path.Combine(second.Root, Path.GetRelativePath(first.Root, path));
            byte[] contents = File.ReadAllBytes(secondPath);
            Encoding encoding = kind == "config-utf16" ? Encoding.Unicode : Encoding.UTF8;
            byte[] originalRoot = encoding.GetBytes(first.Root);
            byte[] changedRoot = encoding.GetBytes(second.Root);
            Assert.Equal(originalRoot.Length, changedRoot.Length);
            int offset = contents.AsSpan().IndexOf(originalRoot);
            Assert.True(offset >= 0);
            byte[] changedContents = (byte[])contents.Clone();
            changedRoot.CopyTo(changedContents, offset);
            File.WriteAllBytes(secondPath, changedContents);
            Assert.True(second.Task.TryGetCacheKey(secondHost, out string changed));
            Assert.NotEqual(firstKey, changed);
            File.WriteAllBytes(secondPath, contents);
            Assert.True(second.Task.TryGetCacheKey(secondHost, out string restored));
            Assert.Equal(firstKey, restored);
        }

        [Fact]
        public void CacheDescriptionDoesNotDependOnArgumentConstruction()
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            test.Task.TrimMode = "copy";
            MethodInfo describe = typeof(ILLink).GetMethod("DescribeInvocation", BindingFlags.Instance | BindingFlags.NonPublic);
            var description = Assert.IsType<InvocationDescription>(
                describe.Invoke(test.Task, new object[] { host, "", "" }));

            Assert.Contains(test.Task.AssemblyPaths[0].ItemSpec, description.Inputs.Files);
            Assert.Contains("copy", description.Context);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SourceRootMappingsAreReadOnlyWhenDescribingSupportedArguments(bool unsupportedArgs)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            var root = new CountingTaskItem(test.Task.SourceRoots[0]);
            test.Task.SourceRoots[0] = root;
            if (unsupportedArgs)
                test.Task.ExtraArgs = "--help";

            string response = test.Task.GetResponseFileCommands();
            Assert.Contains("--pathmap", response);
            Assert.Equal(1, root.MappedPathReads);
            Assert.Equal(!unsupportedArgs, test.Task.TryGetCacheKey(host, out _));
            Assert.Equal(unsupportedArgs ? 2 : 3, root.MappedPathReads);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CacheKeyInventoriesEverySuppliedAssembly(bool reference)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string response = test.Task.GetResponseFileCommands();
            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            string ignored = Path.Combine(test.Root, "ignored", "Input.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(ignored));
            File.Copy(test.Task.AssemblyPaths[0].ItemSpec, ignored);
            var item = new TaskItem(ignored);
            if (reference)
                test.Task.ReferenceAssemblyPaths = test.Task.ReferenceAssemblyPaths.Append(item).ToArray();
            else
                test.Task.AssemblyPaths = test.Task.AssemblyPaths.Append(item).ToArray();

            Assert.Equal(response, test.Task.GetResponseFileCommands());
            Assert.True(test.Task.TryGetCacheKey(host, out string added));
            Assert.Contains(ignored, test.Task.CacheDescription.Inputs.Files);
            Assert.NotEqual(original, added);
            File.AppendAllText(ignored, "changed");
            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.NotEqual(added, changed);
            File.Delete(ignored);
            Assert.False(test.Task.TryGetCacheKey(host, out _));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("bad\"path")]
        public void InvocationDescriptionKeepsTaskInputs(string invalidOutputPath)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string tool = test.Task.ILLinkPath;
            string input = test.Task.AssemblyPaths[0].ItemSpec;
            string reference = test.Task.ReferenceAssemblyPaths[0].ItemSpec;
            string xml = Path.Combine(test.Root, "roots.xml");
            string output = invalidOutputPath ?? Path.Combine(test.Root, "output");
            test.Task.OutputDirectory = new TaskItem(output);
            test.Task.TrimMode = "copy";
            test.Task.ExtraArgs = $"  --ignore-link-attributes true   --substitutions \"{xml}\"  ";
            string response = test.Task.GetResponseFileCommands();
            Assert.Contains($"-x \"{xml}\"", response);
            Assert.Contains($"-reference \"{input}\"", response);
            Assert.Contains($"--substitutions \"{xml}\"", response);
            Assert.Contains($"-out \"{output}\"", response);
            Assert.Contains(test.Task.ExtraArgs, response);

            if (invalidOutputPath is not null)
            {
                Assert.False(test.Task.TryGetCacheKey(host, out _));
                Assert.Null(test.Task.CacheDescription);
            }
            else
            {
                Assert.True(test.Task.TryGetCacheKey(host, out _));
                InvocationDescription description = test.Task.CacheDescription;
                Assert.Contains("copy", description.Context);
                Assert.Contains(nameof(ILLink.AssemblyPaths), description.Context);
                Assert.DoesNotContain(input, description.Context);
                Assert.Equal(new[] { xml, tool, xml, input, reference }, description.Inputs.OrderedPaths);
                Assert.Contains(input, description.Inputs.Files);
                Assert.Contains(reference, description.Inputs.Files);
                Assert.Equal(output, description.Outputs.DirectoryPath);
            }
        }

        [Theory]
        [MemberData(nameof(InvocationDirectoryNames))]
        public void CacheInvocationTracksMultilinePaths(string name)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string directory = Path.Combine(test.Root, name);
            Directory.CreateDirectory(directory);
            string input = Path.Combine(directory, "Input.dll");
            File.Copy(test.Task.AssemblyPaths[0].ItemSpec, input);
            test.Task.AssemblyPaths[0].ItemSpec = input;
            test.Task.OutputDirectory = new TaskItem(Path.Combine(directory, "output"));
            test.Task.ExtraArgs = $"--ignore-link-attributes true -d \"{directory}\"";
            Assert.True(test.Task.TryGetCacheKey(host, out string original));
            var arguments = new Queue<string>();
            using var response = new StringReader(test.Task.CacheInvocation.Value.ResponseFile);
            Driver.ParseResponseFile(response, arguments);
            Assert.Contains(input, arguments);
            Assert.Contains(directory, arguments);
            Assert.Contains(test.Task.OutputDirectory.ItemSpec, arguments);

            Assert.Contains(input, test.Task.CacheDescription.Inputs.Files);
            File.AppendAllText(input, "changed");
            Assert.True(test.Task.TryGetCacheKey(host, out string changed));
            Assert.NotEqual(original, changed);
        }

        public static IEnumerable<object[]> InvocationDirectoryNames() =>
            new[] { "directory with spaces", "line\nbreak", "line\rbreak" }
                .Where(name => name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                .Select(name => new object[] { name });

        [Theory]
        [InlineData(nameof(ILLink.SingleWarn), true)]
        [InlineData(nameof(ILLink.TrimMode), "copy")]
        [InlineData(nameof(ILLink.DefaultAction), "skip")]
        [InlineData(nameof(ILLink.NoWarn), "2026")]
        [InlineData(nameof(ILLink.Warn), "5")]
        [InlineData(nameof(ILLink.TreatWarningsAsErrors), true)]
        [InlineData(nameof(ILLink.WarningsAsErrors), "2026")]
        [InlineData(nameof(ILLink.WarningsNotAsErrors), "2026")]
        [InlineData(nameof(ILLink.BeforeFieldInit), false)]
        [InlineData(nameof(ILLink.OverrideRemoval), false)]
        [InlineData(nameof(ILLink.UnreachableBodies), false)]
        [InlineData(nameof(ILLink.UnusedInterfaces), false)]
        [InlineData(nameof(ILLink.IPConstProp), false)]
        [InlineData(nameof(ILLink.Sealer), false)]
        [InlineData(nameof(ILLink.RemoveSymbols), false)]
        [InlineData(nameof(ILLink.PreserveSymbolPaths), true)]
        public void CacheKeyTracksTaskSettings(string parameter, object value)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            Assert.True(test.Task.TryGetCacheKey(host, out string before));

            typeof(ILLink).GetProperty(parameter).SetValue(test.Task, value);

            Assert.True(test.Task.TryGetCacheKey(host, out string after));
            Assert.NotEqual(before, after);
        }

        [Theory]
        [InlineData("TrimMode", "copy")]
        [InlineData("IsTrimmable", "false")]
        [InlineData("BeforeFieldInit", "false")]
        [InlineData("OverrideRemoval", "false")]
        [InlineData("UnreachableBodies", "false")]
        [InlineData("UnusedInterfaces", "false")]
        [InlineData("IPConstProp", "false")]
        [InlineData("Sealer", "false")]
        [InlineData("TrimmerSingleWarn", "true")]
        public void CacheKeyTracksAssemblyMetadata(string metadata, string value)
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            Assert.True(test.Task.TryGetCacheKey(host, out string before));

            test.Task.AssemblyPaths[0].SetMetadata(metadata, value);

            Assert.True(test.Task.TryGetCacheKey(host, out string after));
            Assert.NotEqual(before, after);
        }

        [Fact]
        public void CacheKeyCoversAllTaskParameters()
        {
            var parameterMutations = new Dictionary<string, (bool Cacheable, Action<OutputDirectoryTest> Mutate)>
            {
                [nameof(ILLink.AssemblyPaths)] = (true, test =>
                {
                    string extra = Path.Combine(test.Root, "inputs", "Extra.dll");
                    WriteTestAssembly(extra);
                    test.Task.AssemblyPaths = test.Task.AssemblyPaths.Append(new TaskItem(extra)).ToArray();
                }),
                [nameof(ILLink.ReferenceAssemblyPaths)] = (true, test =>
                {
                    string extra = Path.Combine(test.Root, "inputs", "ExtraRef.dll");
                    WriteTestAssembly(extra);
                    test.Task.ReferenceAssemblyPaths = test.Task.ReferenceAssemblyPaths.Append(new TaskItem(extra)).ToArray();
                }),
                [nameof(ILLink.RootAssemblyNames)] = (true, test =>
                    test.Task.RootAssemblyNames = test.Task.RootAssemblyNames.Append(new TaskItem("ExtraRoot", new Dictionary<string, string> { { "RootMode", "all" } })).ToArray()),
                [nameof(ILLink.OutputDirectory)] = (true, test =>
                    test.Task.OutputDirectory = new TaskItem(Path.Combine(test.Root, "other-output"))),
                [nameof(ILLink.SourceRoots)] = (true, test =>
                    test.Task.SourceRoots = null),
                [nameof(ILLink.NoWarn)] = (true, test => test.Task.NoWarn = "2026"),
                [nameof(ILLink.Warn)] = (true, test => test.Task.Warn = "5"),
                [nameof(ILLink.TreatWarningsAsErrors)] = (true, test => test.Task.TreatWarningsAsErrors = true),
                [nameof(ILLink.SingleWarn)] = (true, test => test.Task.SingleWarn = true),
                [nameof(ILLink.WarningsAsErrors)] = (true, test => test.Task.WarningsAsErrors = "2026"),
                [nameof(ILLink.WarningsNotAsErrors)] = (true, test => test.Task.WarningsNotAsErrors = "2026"),
                [nameof(ILLink.RootDescriptorFiles)] = (true, test =>
                {
                    string extra = Path.Combine(test.Root, "extra-roots.xml");
                    File.WriteAllText(extra, "<linker/>");
                    test.Task.RootDescriptorFiles = test.Task.RootDescriptorFiles.Append(new TaskItem(extra)).ToArray();
                }),
                [nameof(ILLink.BeforeFieldInit)] = (true, test => test.Task.BeforeFieldInit = false),
                [nameof(ILLink.OverrideRemoval)] = (true, test => test.Task.OverrideRemoval = false),
                [nameof(ILLink.UnreachableBodies)] = (true, test => test.Task.UnreachableBodies = false),
                [nameof(ILLink.UnusedInterfaces)] = (true, test => test.Task.UnusedInterfaces = false),
                [nameof(ILLink.IPConstProp)] = (true, test => test.Task.IPConstProp = false),
                [nameof(ILLink.Sealer)] = (true, test => test.Task.Sealer = false),
                [nameof(ILLink.FeatureSettings)] = (true, test =>
                    test.Task.FeatureSettings = new ITaskItem[] { new TaskItem("TestFeature", new Dictionary<string, string> { { "Value", "true" } }) }),
                [nameof(ILLink.KeepMetadata)] = (true, test =>
                    test.Task.KeepMetadata = new ITaskItem[] { new TaskItem("parametername") }),
                [nameof(ILLink.RemoveSymbols)] = (true, test => test.Task.RemoveSymbols = false),
                [nameof(ILLink.PreserveSymbolPaths)] = (true, test => test.Task.PreserveSymbolPaths = true),
                [nameof(ILLink.TrimMode)] = (true, test => test.Task.TrimMode = "copy"),
                [nameof(ILLink.DefaultAction)] = (true, test => test.Task.DefaultAction = "skip"),
                [nameof(ILLink.ExtraArgs)] = (true, test => test.Task.ExtraArgs = "--ignore-link-attributes true --feature TestFeature true"),
                [nameof(ILLink.ILLinkPath)] = (true, test =>
                {
                    string copy = Path.Combine(test.Root, "tools", "illink-copy.dll");
                    File.Copy(test.Task.ILLinkPath, copy);
                    test.Task.ILLinkPath = copy;
                }),
                [nameof(ILLink.CustomData)] = (false, test =>
                    test.Task.CustomData = new ITaskItem[] { new TaskItem("Key", new Dictionary<string, string> { { "Value", "Val" } }) }),
                [nameof(ILLink.CustomSteps)] = (false, test =>
                    test.Task.CustomSteps = new ITaskItem[] { new TaskItem("step.dll", new Dictionary<string, string> { { "Type", "StepType" } }) }),
                [nameof(ILLink.DumpDependencies)] = (false, test => test.Task.DumpDependencies = true),
                [nameof(ILLink.DependenciesFileFormat)] = (false, test => test.Task.DependenciesFileFormat = "xml"),
            };

            string[] declaredProperties = typeof(ILLink)
                .GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(declaredProperties, parameterMutations.Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray());

            foreach (var (name, (cacheable, mutate)) in parameterMutations)
            {
                using var test = new OutputDirectoryTest();
                string host = PrepareCacheKeyTest(test);
                string beforeCommandLine = test.Task.GetCommandLineCommands();
                string beforeResponse = test.Task.GetResponseFileCommands();
                Assert.True(test.Task.TryGetCacheKey(host, out string beforeKey));

                mutate(test);

                string afterCommandLine = test.Task.GetCommandLineCommands();
                string afterResponse = test.Task.GetResponseFileCommands();
                Assert.True(beforeCommandLine != afterCommandLine || beforeResponse != afterResponse,
                    $"Mutating {name} did not change generated tool arguments.");

                bool afterCacheable = test.Task.TryGetCacheKey(host, out string afterKey);
                Assert.Equal(cacheable, afterCacheable);
                if (cacheable)
                    Assert.NotEqual(beforeKey, afterKey);
            }
        }

        [Fact]
        public void TaskPathMapsDiagnosticOriginsAndSharesCachedWarningsAcrossRoots()
        {
            RemoteExecutor.Invoke(static () =>
            {
                using var first = new OutputDirectoryTest();
                using var second = new OutputDirectoryTest();
                string cacheDirectory = Path.Combine(first.Root, "cache");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "true");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);

                string descriptorContent = "<linker><assembly fullname=\"Input\"><type fullname=\"MissingExternalType\" /></assembly></linker>";
                byte[] embeddedDescriptor = Encoding.UTF8.GetBytes("<linker><assembly fullname=\"Input\"><type fullname=\"MissingEmbeddedType\" /></assembly></linker>");
                string firstInput = Path.Combine(first.Root, "Input.dll");
                using (var assembly = Mono.Cecil.AssemblyDefinition.CreateAssembly(
                    new Mono.Cecil.AssemblyNameDefinition("Input", new Version(1, 0)), "Input", Mono.Cecil.ModuleKind.Dll))
                {
                    var ctor = assembly.MainModule.ImportReference(
                        typeof(AssemblyMetadataAttribute).GetConstructor(new[] { typeof(string), typeof(string) }));
                    var attr = new Mono.Cecil.CustomAttribute(ctor);
                    attr.ConstructorArguments.Add(new Mono.Cecil.CustomAttributeArgument(assembly.MainModule.TypeSystem.String, "IsTrimmable"));
                    attr.ConstructorArguments.Add(new Mono.Cecil.CustomAttributeArgument(assembly.MainModule.TypeSystem.String, "invalid"));
                    assembly.CustomAttributes.Add(attr);
                    assembly.MainModule.Resources.Add(new Mono.Cecil.EmbeddedResource(
                        "ILLink.Descriptors.xml", Mono.Cecil.ManifestResourceAttributes.Public, embeddedDescriptor));
                    assembly.Write(firstInput);
                }
                File.WriteAllText(Path.Combine(first.Root, "descriptor.xml"), descriptorContent);
                File.Copy(firstInput, Path.Combine(second.Root, "Input.dll"));
                File.WriteAllText(Path.Combine(second.Root, "descriptor.xml"), descriptorContent);

                foreach (var test in new[] { first, second })
                {
                    var task = new ILLink
                    {
                        BuildEngine = test.BuildEngine,
                        SourceRoots = test.Task.SourceRoots,
                        OutputDirectory = test.Task.OutputDirectory,
                        ToolPath = test.Task.ToolPath,
                        ToolExe = test.Task.ToolExe,
                        ILLinkPath = test.Task.ILLinkPath,
                        AssemblyPaths = new ITaskItem[] { new TaskItem(Path.Combine(test.Root, "Input.dll")) },
                        ReferenceAssemblyPaths = new ITaskItem[] { new TaskItem(typeof(object).Assembly.Location) },
                        RootAssemblyNames = new ITaskItem[] { new TaskItem("Input", new Dictionary<string, string> { { "RootMode", "library" } }) },
                        RootDescriptorFiles = new ITaskItem[] { new TaskItem(Path.Combine(test.Root, "descriptor.xml")) },
                        TrimMode = "partial",
                        ExtraArgs = null
                    };
                    Assert.True(task.Execute(), string.Join(Environment.NewLine, test.BuildEngine.Errors.Select(e => e.Message)));
                }

                Assert.Contains(first.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache stored:"));
                Assert.Contains(second.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache hit:"));

                var firstWarnings = first.BuildEngine.Warnings.Select(w => (w.File, w.Code, w.Message)).ToArray();
                var secondWarnings = second.BuildEngine.Warnings.Select(w => (w.File, w.Code, w.Message)).ToArray();
                Assert.Equal(firstWarnings, secondWarnings);

                Assert.Contains(firstWarnings, w => w.File == "/_/descriptor.xml" && w.Message.Contains("MissingExternalType"));
                Assert.Contains(firstWarnings, w => w.File == "/_/Input.dll" && w.Message.Contains("IsTrimmable"));
                Assert.Contains(firstWarnings, w => w.File.StartsWith("resource ILLink.Descriptors.xml in Input", StringComparison.Ordinal) && w.Message.Contains("MissingEmbeddedType"));
                Assert.DoesNotContain(firstWarnings, w => w.File.Contains(first.Root, StringComparison.OrdinalIgnoreCase) || w.Message.Contains(first.Root, StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(secondWarnings, w => w.File.Contains(first.Root, StringComparison.OrdinalIgnoreCase) || w.File.Contains(second.Root, StringComparison.OrdinalIgnoreCase));
            }).Dispose();
        }

        [Fact]
        public void QuotedSourceRootIsRejectedBeforePathMapEmission()
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            test.Task.SourceRoots = new ITaskItem[]
            {
                new TaskItem(Path.Combine(test.Root, "quote\"root"), new Dictionary<string, string> { { "MappedPath", "/_/" } })
            };

            string response = test.Task.GetResponseFileCommands();
            Assert.DoesNotContain("--pathmap", response);
            Assert.True(test.Task.TryGetCacheKey(host, out _));
            Assert.Contains(test.BuildEngine.Messages, message => message.Message.Contains("ILLink cache key is path-dependent:"));
        }

        [Fact]
        public void RenamedReferenceWithSymbolsIsNotWaivedFromSymbolChecks()
        {
            using var first = new OutputDirectoryTest();
            using var second = new OutputDirectoryTest();
            string firstHost = PrepareCacheKeyTest(first);
            string secondHost = PrepareCacheKeyTest(second);
            string actualPath = Path.Combine(first.Root, "Actual.dll");
            WriteSymbolAssembly(actualPath, "/_/src/Actual.cs");
            string firstRenamed = Path.Combine(first.Root, "inputs", "Renamed.dll");
            string secondRenamed = Path.Combine(second.Root, "inputs", "Renamed.dll");
            File.Copy(actualPath, firstRenamed);
            File.Copy(Path.ChangeExtension(actualPath, ".pdb"), Path.ChangeExtension(firstRenamed, ".pdb"));
            File.Copy(actualPath, secondRenamed);
            File.Copy(Path.ChangeExtension(actualPath, ".pdb"), Path.ChangeExtension(secondRenamed, ".pdb"));

            foreach (var (test, renamed) in new[] { (first, firstRenamed), (second, secondRenamed) })
            {
                test.Task.RemoveSymbols = false;
                test.Task.PreserveSymbolPaths = false;
                test.Task.ReferenceAssemblyPaths = new ITaskItem[] { new TaskItem(renamed) };
            }

            Assert.True(first.Task.TryGetCacheKey(firstHost, out string firstKey));
            Assert.True(second.Task.TryGetCacheKey(secondHost, out string secondKey));
            Assert.NotEqual(firstKey, secondKey);
            Assert.Contains(first.BuildEngine.Messages, message => message.Message.Contains("Portable PDB emission without PreserveSymbolPaths"));
        }

        [Fact]
        public void TrailingSeparatorOnDescriptorFileBypassesCache()
        {
            using var test = new OutputDirectoryTest();
            string host = PrepareCacheKeyTest(test);
            string descriptor = test.Task.RootDescriptorFiles[0].ItemSpec;
            test.Task.RootDescriptorFiles = new ITaskItem[] { new TaskItem(descriptor + Path.DirectorySeparatorChar) };

            Assert.False(test.Task.TryGetCacheKey(host, out string key));
            Assert.Empty(key);
            Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache bypassed:"));
        }

        [Fact]
        public void RelativeExternalXmlResolvesToFullPathWithoutPathMap()
        {
            RemoteExecutor.Invoke(static () =>
            {
                using var test = new OutputDirectoryTest();
                string input = Path.Combine(test.Root, "Input.dll");
                WriteTestAssembly(input);
                string descriptor = Path.Combine(test.Root, "descriptor.xml");
                File.WriteAllText(descriptor, "<linker><assembly fullname=\"Input\"><type fullname=\"MissingType\" /></assembly></linker>");
                string siblingDir = Path.Combine(test.Root, "sibling");
                Directory.CreateDirectory(siblingDir);

                string originalCwd = Environment.CurrentDirectory;
                try
                {
                    Environment.CurrentDirectory = siblingDir;
                    var task = new ILLink
                    {
                        BuildEngine = test.BuildEngine,
                        SourceRoots = null,
                        OutputDirectory = test.Task.OutputDirectory,
                        ToolPath = test.Task.ToolPath,
                        ToolExe = test.Task.ToolExe,
                        ILLinkPath = test.Task.ILLinkPath,
                        AssemblyPaths = new ITaskItem[] { new TaskItem(input) },
                        ReferenceAssemblyPaths = new ITaskItem[] { new TaskItem(typeof(object).Assembly.Location) },
                        RootAssemblyNames = new ITaskItem[] { new TaskItem("Input", new Dictionary<string, string> { { "RootMode", "library" } }) },
                        RootDescriptorFiles = new ITaskItem[] { new TaskItem(Path.Combine("..", "descriptor.xml")) },
                        TrimMode = "partial",
                        ExtraArgs = null
                    };
                    Assert.True(task.Execute(), string.Join(Environment.NewLine, test.BuildEngine.Errors.Select(e => e.Message)));
                }
                finally
                {
                    Environment.CurrentDirectory = originalCwd;
                }

                Assert.Contains(test.BuildEngine.Warnings, w => w.File == Path.GetFullPath(descriptor) && w.Message.Contains("MissingType"));
            }).Dispose();
        }

        private sealed class CountingTaskItem(ITaskItem item) : ITaskItem
        {
            public int MappedPathReads { get; private set; }
            public string ItemSpec { get => item.ItemSpec; set => item.ItemSpec = value; }
            public int MetadataCount => item.MetadataCount;
            public ICollection MetadataNames => item.MetadataNames;
            public IDictionary CloneCustomMetadata() => item.CloneCustomMetadata();
            public void CopyMetadataTo(ITaskItem destinationItem) => item.CopyMetadataTo(destinationItem);
            public void RemoveMetadata(string metadataName) => item.RemoveMetadata(metadataName);
            public void SetMetadata(string metadataName, string metadataValue) => item.SetMetadata(metadataName, metadataValue);

            public string GetMetadata(string metadataName)
            {
                if (metadataName == "MappedPath")
                    MappedPathReads++;
                return item.GetMetadata(metadataName);
            }
        }

        private static void WriteSymbolAssembly(string path, string document, bool physicalCodeView = false, bool embeddedSymbols = false)
        {
            using var assembly = Mono.Cecil.AssemblyDefinition.CreateAssembly(
                new Mono.Cecil.AssemblyNameDefinition(Path.GetFileNameWithoutExtension(path), new Version(1, 0)),
                Path.GetFileName(path), Mono.Cecil.ModuleKind.Dll);
            var type = new Mono.Cecil.TypeDefinition("", "Fixture", Mono.Cecil.TypeAttributes.Public, assembly.MainModule.ImportReference(typeof(object)));
            assembly.MainModule.Types.Add(type);
            var method = new Mono.Cecil.MethodDefinition("Value", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, assembly.MainModule.TypeSystem.Int32);
            type.Methods.Add(method);
            var instruction = Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Ldc_I4, 42);
            method.Body.Instructions.Add(instruction);
            method.Body.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Ret));
            method.DebugInformation.SequencePoints.Add(new Mono.Cecil.Cil.SequencePoint(instruction, new Mono.Cecil.Cil.Document(document))
            {
                StartLine = 1,
                EndLine = 1,
                StartColumn = 1,
                EndColumn = 10
            });
            using var symbols = new MemoryStream();
            assembly.Write(path, new Mono.Cecil.WriterParameters
            {
                WriteSymbols = true,
                SymbolWriterProvider = embeddedSymbols
                    ? new Mono.Cecil.Cil.EmbeddedPortablePdbWriterProvider()
                    : new Mono.Cecil.Cil.PortablePdbWriterProvider(),
                SymbolStream = physicalCodeView || embeddedSymbols ? null : symbols
            });
            if (!physicalCodeView && !embeddedSymbols)
                File.WriteAllBytes(Path.ChangeExtension(path, ".pdb"), symbols.ToArray());
        }

        [Theory]
        [InlineData("warning")]
        [InlineData("suppressed")]
        [InlineData("tool-error")]
        [InlineData("corrupt-output")]
        [InlineData("corrupt-diagnostics")]
        [InlineData("engine-error")]
        [InlineData("engine-per-code")]
        [InlineData("engine-exception")]
        [InlineData("engine-cold")]
        public void TaskReplaysCompilerWarnings(string mode)
        {
            RemoteExecutor.Invoke(static mode =>
            {
                var engine = new WarningPolicyBuildEngine { TreatWarningsAsErrors = mode == "engine-cold" };
                using var test = new OutputDirectoryTest(engine);
                string input = Path.Combine(test.Root, "WarningInput.dll");
                WriteWarningAssembly(input);
                string cacheDirectory = Path.Combine(test.Root, "cache");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "true");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);
                ILLink task = CreateTask();

                Assert.Equal(mode is not ("tool-error" or "engine-cold"), task.Execute());
                if (mode == "engine-cold")
                {
                    Assert.True(task.Log.HasLoggedErrors);
                    Assert.Equal(-1, task.ExitCode);
                    Assert.Equal("IL2026", Assert.Single(engine.Errors).Code);
                    Assert.Contains(engine.Messages, message => message.Message.StartsWith("ILLink cache stored:"));
                    for (int i = 0; i < 2; i++)
                    {
                        engine.Errors.Clear();
                        engine.Warnings.Clear();
                        engine.Messages.Clear();
                        engine.TreatWarningsAsErrors = i == 0;
                        task = CreateTask();
                        Assert.Equal(i == 1, task.Execute());
                        Assert.Equal(i == 0 ? -1 : 0, task.ExitCode);
                        Assert.Contains(engine.Messages, message => message.Message.StartsWith("ILLink cache hit:"));
                        if (i == 0)
                        {
                            Assert.Equal("IL2026", Assert.Single(engine.Errors).Code);
                            Assert.Empty(engine.Warnings);
                        }
                        else
                        {
                            Assert.Equal("IL2026", Assert.Single(engine.Warnings).Code);
                            Assert.Empty(engine.Errors);
                        }
                    }
                    return;
                }
                if (mode == "tool-error")
                {
                    Assert.Equal(1, task.ExitCode);
                    Assert.Contains(test.BuildEngine.Errors, error => error.Code == "IL2026");
                    Assert.False(Directory.Exists(cacheDirectory));
                    return;
                }

                Assert.Equal(0, task.ExitCode);
                BuildWarningEventArgs original = mode == "suppressed" ? null : Assert.Single(test.BuildEngine.Warnings);
                if (original is not null)
                    Assert.Equal("IL2026", original.Code);
                Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache stored:"));
                engine.TreatWarningsAsErrors = mode is "engine-error" or "engine-exception";
                engine.WarningsAsErrors = mode == "engine-per-code" ? "IL2026" : null;
                engine.WarningsNotAsErrors = mode == "engine-exception" ? "IL2026" : null;
                if (mode.StartsWith("engine-", StringComparison.Ordinal))
                    task = CreateTask();
                bool corruptEntry = mode is "corrupt-output" or "corrupt-diagnostics";
                if (corruptEntry)
                {
                    string entry = Assert.Single(Directory.GetDirectories(Path.Combine(cacheDirectory, "v1")));
                    string path = mode == "corrupt-output" ? Path.Combine(entry, "outputs", "WarningInput.dll") : Path.Combine(entry, "diagnostics");
                    File.WriteAllText(path, "corrupt");
                }

                for (int i = 0; i < 2; i++)
                {
                    test.BuildEngine.Warnings.Clear();
                    test.BuildEngine.Messages.Clear();
                    bool escalated = mode is "engine-error" or "engine-per-code";
                    Assert.Equal(!escalated, task.Execute());
                    Assert.Equal(escalated, task.Log.HasLoggedErrors);
                    Assert.Equal(escalated ? -1 : 0, task.ExitCode);
                    Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith(
                        corruptEntry ? "ILLink cache restore failed" : "ILLink cache hit:"));
                    if (original is null)
                    {
                        Assert.Empty(test.BuildEngine.Warnings);
                    }
                    else if (escalated)
                    {
                        BuildErrorEventArgs replayed = Assert.Single(engine.Errors);
                        Assert.Equal(original.Code, replayed.Code);
                        Assert.Equal(original.Message, replayed.Message);
                        Assert.Empty(engine.Warnings);
                    }
                    else
                    {
                        BuildWarningEventArgs replayed = Assert.Single(test.BuildEngine.Warnings);
                        Assert.Equal(original.Code, replayed.Code);
                        Assert.Equal(original.Message, replayed.Message);
                        Assert.Equal(original.File, replayed.File);
                        Assert.Equal(original.Subcategory, replayed.Subcategory);
                        Assert.Equal(original.LineNumber, replayed.LineNumber);
                        Assert.Equal(original.ColumnNumber, replayed.ColumnNumber);
                        Assert.Equal(original.EndLineNumber, replayed.EndLineNumber);
                        Assert.Equal(original.EndColumnNumber, replayed.EndColumnNumber);
                    }
                    if (!escalated)
                        Assert.Empty(test.BuildEngine.Errors);
                    if (escalated)
                        break;
                }

                ILLink CreateTask() => new ILLink
                {
                    BuildEngine = test.BuildEngine,
                    ToolPath = test.Task.ToolPath,
                    ToolExe = test.Task.ToolExe,
                    ILLinkPath = test.Task.ILLinkPath,
                    SourceRoots = test.Task.SourceRoots,
                    AssemblyPaths = new ITaskItem[] { new TaskItem(input) },
                    ReferenceAssemblyPaths = Directory.GetFiles(Path.GetDirectoryName(typeof(object).Assembly.Location), "*.dll")
                        .Where(Utils.IsManagedAssembly)
                        .Select(path => (ITaskItem)new TaskItem(path)).ToArray(),
                    RootAssemblyNames = new ITaskItem[] { new TaskItem("WarningInput", new Dictionary<string, string> { { "RootMode", "EntryPoint" } }) },
                    OutputDirectory = new TaskItem(test.Output),
                    TreatWarningsAsErrors = mode == "tool-error",
                    NoWarn = mode == "suppressed" ? "IL2026" : null,
                    SingleWarn = false
                };
            }, mode).Dispose();
        }

        [Theory]
        [InlineData("unchanged")]
        [InlineData("stdout-importance")]
        [InlineData("stderr-importance")]
        [InlineData("stderr-as-error")]
        [InlineData("cold-stderr-as-error")]
        public void TaskReplaysCurrentStreamPolicy(string mode)
        {
            RemoteExecutor.Invoke(static mode =>
            {
                var engine = new DeferredOutputBuildEngine();
                using var test = new OutputDirectoryTest(engine);
                string input = Path.Combine(test.Root, "Input.dll");
                WriteTestAssembly(input);
                string tool = Path.Combine(test.Root, "OutputTool.dll");
                WriteOutputTool(tool);
                File.Copy(Path.ChangeExtension(typeof(TaskArgumentTests).Assembly.Location, ".runtimeconfig.json"),
                    Path.ChangeExtension(tool, ".runtimeconfig.json"));
                string cacheDirectory = Path.Combine(test.Root, "cache");
                engine.CacheDirectory = cacheDirectory;
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "true");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);
                ILLink task = CreateTask();
                bool coldError = mode == "cold-stderr-as-error";
                task.LogStandardErrorAsError = coldError;

                Assert.Equal(!coldError, task.Execute());
                if (coldError)
                {
                    Assert.Equal(-1, task.ExitCode);
                    Assert.Equal(2, test.BuildEngine.Errors.Count);
                    Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache stored:"));
                    test.BuildEngine.Errors.Clear();
                    test.BuildEngine.Messages.Clear();
                    task = CreateTask();
                    Assert.True(task.Execute());
                    Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache hit:"));
                    Assert.Empty(test.BuildEngine.Errors);
                    Assert.Equal("IL2026", Assert.Single(test.BuildEngine.Warnings).Code);
                    Assert.Single(test.BuildEngine.Messages, message => message.Message == "stderr {0}");
                    return;
                }

                Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache stored:"));
                Assert.Equal(MessageImportance.Low, Assert.Single(test.BuildEngine.Messages, message => message.Message == "stdout {0}").Importance);
                Assert.Equal(MessageImportance.High, Assert.Single(test.BuildEngine.Messages, message => message.Message == "stderr {0}").Importance);
                Assert.Equal("IL2026", Assert.Single(test.BuildEngine.Warnings).Code);
                test.BuildEngine.Messages.Clear();
                test.BuildEngine.Warnings.Clear();

                task = CreateTask();
                task.StandardOutputImportance = mode == "stdout-importance" ? "hIgH" : null;
                task.StandardErrorImportance = mode == "stderr-importance" ? "Low" : null;
                task.LogStandardErrorAsError = mode == "stderr-as-error";
                bool escalated = task.LogStandardErrorAsError;
                Assert.Equal(!escalated, task.Execute());
                Assert.Equal(escalated ? -1 : 0, task.ExitCode);
                Assert.Contains(test.BuildEngine.Messages, message => message.Message.StartsWith("ILLink cache hit:"));
                Assert.Single(Directory.GetDirectories(Path.Combine(cacheDirectory, "v1")));
                Assert.Equal(mode == "stdout-importance" ? MessageImportance.High : MessageImportance.Low,
                    Assert.Single(test.BuildEngine.Messages, message => message.Message == "stdout {0}").Importance);
                if (escalated)
                {
                    Assert.Empty(test.BuildEngine.Warnings);
                    Assert.Contains(test.BuildEngine.Errors, error => error.Message == "stderr {0}");
                    Assert.Contains(test.BuildEngine.Errors, error =>
                        error.Message == "source.cs(4,2,4,8): Trim analysis warning IL2026: warning {0}");
                    Assert.Equal(2, test.BuildEngine.Errors.Count);
                }
                else
                {
                    Assert.Empty(test.BuildEngine.Errors);
                    Assert.Equal(mode == "stderr-importance" ? MessageImportance.Low : MessageImportance.High,
                        Assert.Single(test.BuildEngine.Messages, message => message.Message == "stderr {0}").Importance);
                    BuildWarningEventArgs warning = Assert.Single(test.BuildEngine.Warnings);
                    Assert.Equal("IL2026", warning.Code);
                    Assert.Equal("warning {0}", warning.Message);
                    Assert.Equal("Trim analysis", warning.Subcategory);
                    Assert.Equal("source.cs", warning.File);
                    Assert.Equal(4, warning.LineNumber);
                    Assert.Equal(2, warning.ColumnNumber);
                    Assert.Equal(4, warning.EndLineNumber);
                    Assert.Equal(8, warning.EndColumnNumber);
                }

                ILLink CreateTask() => new ILLink
                {
                    BuildEngine = test.BuildEngine,
                    ToolPath = test.Task.ToolPath,
                    ToolExe = test.Task.ToolExe,
                    ILLinkPath = tool,
                    SourceRoots = test.Task.SourceRoots,
                    AssemblyPaths = new ITaskItem[] { new TaskItem(input) },
                    RootAssemblyNames = new ITaskItem[] { new TaskItem("Input") },
                    OutputDirectory = new TaskItem(test.Output)
                };
            }, mode).Dispose();
        }

        [Fact]
        public void TaskReplaysOutputAndClearsCaptureAfterExecutionException()
        {
            RemoteExecutor.Invoke(static () =>
            {
                using var test = new OutputDirectoryTest();
                string input = Path.Combine(test.Root, "Input.dll");
                WriteTestAssembly(input);
                string tool = Path.Combine(test.Root, "OutputTool.dll");
                WriteOutputTool(tool);
                File.Copy(Path.ChangeExtension(typeof(TaskArgumentTests).Assembly.Location, ".runtimeconfig.json"),
                    Path.ChangeExtension(tool, ".runtimeconfig.json"));
                string cacheDirectory = Path.Combine(test.Root, "cache");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "true");
                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE_PATH", cacheDirectory);
                var task = new ThrowingExecutionTask
                {
                    BuildEngine = test.BuildEngine,
                    ToolPath = test.Task.ToolPath,
                    ToolExe = test.Task.ToolExe,
                    ILLinkPath = tool,
                    SourceRoots = test.Task.SourceRoots,
                    AssemblyPaths = new ITaskItem[] { new TaskItem(input) },
                    RootAssemblyNames = new ITaskItem[] { new TaskItem("Input") },
                    OutputDirectory = new TaskItem(test.Output),
                    ThrowAfterExecution = true
                };

                InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => task.Execute());

                Assert.Equal("execute", exception.Message);
                AssertOutput();
                Assert.False(Directory.Exists(cacheDirectory));
                test.BuildEngine.Messages.Clear();
                test.BuildEngine.Warnings.Clear();

                Environment.SetEnvironmentVariable("ILLINK_EXPERIMENTAL_CACHE", "false");
                task.ThrowAfterExecution = false;
                Assert.True(task.Execute());
                AssertOutput();

                void AssertOutput()
                {
                    Assert.Single(test.BuildEngine.Messages, message => message.Message == "stdout {0}");
                    Assert.Single(test.BuildEngine.Messages, message => message.Message == "stderr {0}");
                    Assert.Equal("IL2026", Assert.Single(test.BuildEngine.Warnings).Code);
                    Assert.Empty(test.BuildEngine.Errors);
                }
            }).Dispose();
        }

        private sealed class ThrowingExecutionTask : ILLink
        {
            internal bool ThrowAfterExecution { get; set; }

            protected override int ExecuteToolCore(string pathToTool, string responseFileCommands, string commandLineCommands)
            {
                int exitCode = base.ExecuteToolCore(pathToTool, responseFileCommands, commandLineCommands);
                if (ThrowAfterExecution)
                    throw new InvalidOperationException("execute");

                return exitCode;
            }
        }

        private sealed class DeferredOutputBuildEngine : MockBuildEngine, IBuildEngine
        {
            internal string CacheDirectory { get; set; }

            void IBuildEngine.LogMessageEvent(BuildMessageEventArgs e)
            {
                if (e.Message is "stdout {0}" or "stderr {0}")
                    Assert.True(Directory.Exists(CacheDirectory));
                base.LogMessageEvent(e);
            }

            void IBuildEngine.LogWarningEvent(BuildWarningEventArgs e)
            {
                Assert.True(Directory.Exists(CacheDirectory));
                base.LogWarningEvent(e);
            }

            void IBuildEngine.LogErrorEvent(BuildErrorEventArgs e)
            {
                Assert.True(Directory.Exists(CacheDirectory));
                base.LogErrorEvent(e);
            }
        }

        private static void WriteOutputTool(string path)
        {
            using var assembly = Mono.Cecil.AssemblyDefinition.CreateAssembly(
                new Mono.Cecil.AssemblyNameDefinition("OutputTool", new Version(1, 0)),
                "OutputTool.dll", Mono.Cecil.ModuleKind.Console);
            Mono.Cecil.ModuleDefinition module = assembly.MainModule;
            var type = new Mono.Cecil.TypeDefinition("", "Program", Mono.Cecil.TypeAttributes.Public, module.TypeSystem.Object);
            module.Types.Add(type);
            var main = new Mono.Cecil.MethodDefinition("Main",
                Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, module.TypeSystem.Void);
            Mono.Cecil.Cil.ILProcessor il = main.Body.GetILProcessor();
            il.Emit(Mono.Cecil.Cil.OpCodes.Ldstr, "stdout {0}");
            il.Emit(Mono.Cecil.Cil.OpCodes.Call, module.ImportReference(
                typeof(Console).GetMethod(nameof(Console.WriteLine), new[] { typeof(string) })));
            foreach (string line in new[] { "stderr {0}", "source.cs(4,2,4,8): Trim analysis warning IL2026: warning {0}" })
            {
                il.Emit(Mono.Cecil.Cil.OpCodes.Call, module.ImportReference(typeof(Console).GetProperty(nameof(Console.Error)).GetMethod));
                il.Emit(Mono.Cecil.Cil.OpCodes.Ldstr, line);
                il.Emit(Mono.Cecil.Cil.OpCodes.Callvirt, module.ImportReference(
                    typeof(TextWriter).GetMethod(nameof(TextWriter.WriteLine), new[] { typeof(string) })));
            }
            il.Emit(Mono.Cecil.Cil.OpCodes.Ret);
            type.Methods.Add(main);
            module.EntryPoint = main;
            assembly.Write(path);
        }

        private static void WriteWarningAssembly(string path)
        {
            using var assembly = Mono.Cecil.AssemblyDefinition.CreateAssembly(
                new Mono.Cecil.AssemblyNameDefinition("WarningInput", new Version(1, 0)),
                "WarningInput.dll", Mono.Cecil.ModuleKind.Console);
            Mono.Cecil.ModuleDefinition module = assembly.MainModule;
            var type = new Mono.Cecil.TypeDefinition("", "Program", Mono.Cecil.TypeAttributes.Public, module.TypeSystem.Object);
            module.Types.Add(type);
            var dangerous = new Mono.Cecil.MethodDefinition("Dangerous",
                Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, module.TypeSystem.Void);
            var attribute = new Mono.Cecil.CustomAttribute(module.ImportReference(
                typeof(System.Diagnostics.CodeAnalysis.RequiresUnreferencedCodeAttribute).GetConstructor(new[] { typeof(string) })));
            attribute.ConstructorArguments.Add(new Mono.Cecil.CustomAttributeArgument(module.TypeSystem.String, "Warning replay {0}"));
            dangerous.CustomAttributes.Add(attribute);
            dangerous.Body.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Ret));
            type.Methods.Add(dangerous);
            var main = new Mono.Cecil.MethodDefinition("Main",
                Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, module.TypeSystem.Void);
            main.Body.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Call, dangerous));
            main.Body.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Ret));
            type.Methods.Add(main);
            module.EntryPoint = main;
            assembly.Write(path);
        }

        private static void WriteTestAssembly(string path, string informationalVersion = null, Guid? mvid = null)
        {
            using var assembly = Mono.Cecil.AssemblyDefinition.CreateAssembly(
                new Mono.Cecil.AssemblyNameDefinition(Path.GetFileNameWithoutExtension(path), new Version(1, 0)),
                Path.GetFileName(path), Mono.Cecil.ModuleKind.Dll);
            if (mvid is Guid moduleVersionId)
                assembly.MainModule.Mvid = moduleVersionId;
            if (informationalVersion is not null)
            {
                var constructor = typeof(AssemblyInformationalVersionAttribute).GetConstructor(new[] { typeof(string) });
                var attribute = new Mono.Cecil.CustomAttribute(assembly.MainModule.ImportReference(constructor));
                attribute.ConstructorArguments.Add(new Mono.Cecil.CustomAttributeArgument(assembly.MainModule.TypeSystem.String, informationalVersion));
                assembly.CustomAttributes.Add(attribute);
            }
            assembly.Write(path);
        }

        private static void WriteMetadataLessPE(string path)
        {
            WriteTestAssembly(path);
            byte[] image = File.ReadAllBytes(path);
            using (var pe = new PEReader(new MemoryStream(image)))
            {
                // The CLI header directory precedes the final reserved directory in the PE optional header.
                const int DirectoryEntrySize = 2 * sizeof(int);
                int cliHeaderDirectoryOffset = pe.PEHeaders.PEHeaderStartOffset +
                    pe.PEHeaders.CoffHeader.SizeOfOptionalHeader - 2 * DirectoryEntrySize;
                Array.Clear(image, cliHeaderDirectoryOffset, DirectoryEntrySize);
            }
            File.WriteAllBytes(path, image);
            using var reader = new PEReader(File.OpenRead(path));
            Assert.False(reader.HasMetadata);
        }

        private static string PrepareCacheKeyTest(OutputDirectoryTest test)
        {
            string inputs = Path.Combine(test.Root, "inputs");
            Directory.CreateDirectory(inputs);
            string input = Path.Combine(inputs, "Input.dll");
            string reference = Path.Combine(inputs, "Reference.dll");
            WriteTestAssembly(input);
            WriteTestAssembly(reference);
            foreach (string path in new[]
            {
                "roots.xml", "tools/Mono.Cecil.dll", "tools/Mono.Cecil.Mdb.dll",
                "tools/Mono.Cecil.Pdb.dll", "tools/Mono.Cecil.Rocks.dll", "tools/illink.runtimeconfig.json",
                "host/dotnet", "host/host/fxr/version/hostfxr", "host/shared/Microsoft.NETCore.App/version/runtime"
            })
            {
                string file = Path.Combine(test.Root, path);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, "contents");
            }

            test.Task.AssemblyPaths = new ITaskItem[] { new TaskItem(input) };
            test.Task.ReferenceAssemblyPaths = new ITaskItem[] { new TaskItem(reference) };
            test.Task.RootDescriptorFiles = new ITaskItem[] { new TaskItem(Path.Combine(test.Root, "roots.xml")) };
            test.Task.ILLinkPath = Path.Combine(test.Root, "tools", "illink.dll");
            WriteTestAssembly(test.Task.ILLinkPath, "1.0.0+test");
            test.Task.ExtraArgs = null;
            return Path.Combine(test.Root, "host", "dotnet");
        }

        private sealed class OutputDirectoryTest : IDisposable
        {
            public string Root { get; } = Path.Combine(Path.GetTempPath(), "illink-task-output-" + Guid.NewGuid().ToString("N"));
            public string Output => Path.Combine(Root, "linked output");
            public MockBuildEngine BuildEngine { get; }
            public MockTask Task { get; }

            public OutputDirectoryTest(MockBuildEngine buildEngine = null)
            {
                BuildEngine = buildEngine ?? new MockBuildEngine();
                Directory.CreateDirectory(Root);
                string corelibPath = typeof(object).Assembly.Location;
                string dotnetRoot = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(corelibPath))));
                string dotnetName = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
                Assert.True(File.Exists(Path.Combine(dotnetRoot, dotnetName)));
                Task = new MockTask
                {
                    BuildEngine = BuildEngine,
                    SourceRoots = new ITaskItem[] { new TaskItem(Root, new Dictionary<string, string> { { "MappedPath", "/_/" } }) },
                    OutputDirectory = new TaskItem(Output + Path.DirectorySeparatorChar),
                    ExtraArgs = "--help",
                    ToolPath = dotnetRoot,
                    ToolExe = dotnetName
                };
            }

            public void Dispose() => Directory.Delete(Root, recursive: true);
        }
    }
}
