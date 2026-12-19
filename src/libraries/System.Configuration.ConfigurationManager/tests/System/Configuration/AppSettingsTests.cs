// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Configuration;
using System.IO;
using Xunit;

namespace System.ConfigurationTests
{
    public class AppSettingsTests
    {
        [Fact]
        public void EmptyRuntimeAppSettings()
        {
            var appSettings = ConfigurationManager.AppSettings;
            Assert.NotNull(appSettings);
            Assert.Empty(appSettings);
        }

        [Fact]
        public void EmptyDesignTimeAppSettings()
        {
            using (var temp = new TempConfig(TestData.EmptyConfig))
            {
                var config = ConfigurationManager.OpenExeConfiguration(temp.ExePath);
                Assert.NotNull(config.AppSettings);
                Assert.Empty(config.AppSettings.Settings);
            }
        }

        [Fact]
        public void SimpleAppSettings()
        {
            using (var temp = new TempConfig(TestData.SimpleConfig))
            {
                var config = ConfigurationManager.OpenExeConfiguration(temp.ExePath);
                Assert.NotNull(config.AppSettings);
                Assert.Equal(2, config.AppSettings.Settings.Count);
                Assert.Equal("FooValue", config.AppSettings.Settings["FooKey"].Value);
                Assert.Equal("BarValue", config.AppSettings.Settings["BarKey"].Value);
            }
        }

        [Fact]
        public void AddToAppSettings_NoSave()
        {
            using (var temp = new TempConfig(TestData.EmptyConfig))
            {
                var config = ConfigurationManager.OpenExeConfiguration(temp.ExePath);
                Assert.NotNull(config.AppSettings);
                Assert.Empty(config.AppSettings.Settings);

                config.AppSettings.Settings.Add("NewKey", "NewValue");
                Assert.NotEmpty(config.AppSettings.Settings);
                Assert.Equal("NewValue", config.AppSettings.Settings["NewKey"].Value);

                config = ConfigurationManager.OpenExeConfiguration(temp.ExePath);
                Assert.Empty(config.AppSettings.Settings);
            }
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/21510", TargetFrameworkMonikers.NetFramework)]
        public void AddToAppSettings_Save()
        {
            using (var temp = new TempConfig(TestData.EmptyConfig))
            {
                var config = ConfigurationManager.OpenExeConfiguration(temp.ExePath);
                Assert.NotNull(config.AppSettings);
                Assert.Empty(config.AppSettings.Settings);

                config.AppSettings.Settings.Add("NewKey", "NewValue");
                Assert.NotEmpty(config.AppSettings.Settings);
                Assert.Equal("NewValue", config.AppSettings.Settings["NewKey"].Value);

                config.Save();

                // Make sure we didn't serialize the implicit machine.config
                Assert.False(File.Exists(new ConfigurationFileMap().MachineConfigFilename));

                config = ConfigurationManager.OpenExeConfiguration(temp.ExePath);
                Assert.NotEmpty(config.AppSettings.Settings);
                Assert.Equal("NewValue", config.AppSettings.Settings["NewKey"].Value);
            }
        }

        [Fact]
        public void AddToAppSettings_SaveFull()
        {
            using (var temp = new TempConfig(TestData.EmptyConfig))
            {
                var config = ConfigurationManager.OpenExeConfiguration(temp.ExePath);
                Assert.NotNull(config.AppSettings);
                Assert.Empty(config.AppSettings.Settings);

                config.AppSettings.Settings.Add("A", "1");
                Assert.NotEmpty(config.AppSettings.Settings);
                Assert.NotNull(config.AppSettings.Settings["A"]);
                Assert.Equal("1", config.AppSettings.Settings["A"].Value);

                config.Save(ConfigurationSaveMode.Full);

                config = ConfigurationManager.OpenExeConfiguration(temp.ExePath);
                Assert.NotEmpty(config.AppSettings.Settings);
                Assert.NotNull(config.AppSettings.Settings["A"]);
                Assert.Equal("1", config.AppSettings.Settings["A"].Value);
            }
        }

        [Fact]
        public void AppSettingsCannotLoadFromUser()
        {
            // By default you can't load a section from a user config file- validating that appSettings falls in this bucket
            using (var machine = new TempConfig(TestData.ImplicitMachineConfig))
            using (var exe = new TempConfig(TestData.EmptyConfig))
            using (var user = new TempConfig(TestData.SimpleConfig))
            {
                ExeConfigurationFileMap map = new ExeConfigurationFileMap
                {
                    MachineConfigFilename = machine.ConfigPath,
                    ExeConfigFilename = exe.ConfigPath,
                    RoamingUserConfigFilename = user.ConfigPath
                };

                var config = ConfigurationManager.OpenMappedExeConfiguration(map, ConfigurationUserLevel.PerUserRoaming);

                Assert.Throws<ConfigurationErrorsException>(() => config.AppSettings);
            }
        }

#if NET
        [Theory]
        [InlineData("lockAttributes='value'", true, "value")]
        [InlineData("lockAllAttributesExcept='value'", true, "key")]
        [InlineData("lockItem='true'", true, null)]
        [InlineData("", false, null)]
        public void InheritedAppSettings_OverrideLockedEntry(string locks, bool throws, string lockedAttribute)
        {
            using (var machine = new TempConfig($"""
                <configuration>
                  <configSections>
                    <section name="appSettings" type="{typeof(AppSettingsSection).AssemblyQualifiedName}" />
                  </configSections>
                  <appSettings>
                    <add key="Mode" value="Locked" {locks} />
                  </appSettings>
                </configuration>
                """))
            using (var exe = new TempConfig("""
                <configuration>
                  <appSettings>
                    <add key="Mode" value="Overridden" />
                  </appSettings>
                </configuration>
                """))
            {
                System.Configuration.Configuration parent = ConfigurationManager.OpenMappedMachineConfiguration(
                    new ConfigurationFileMap { MachineConfigFilename = machine.ConfigPath });
                Assert.Equal("Locked", parent.AppSettings.Settings["Mode"].Value);

                var map = new ExeConfigurationFileMap
                {
                    MachineConfigFilename = machine.ConfigPath,
                    ExeConfigFilename = exe.ConfigPath
                };
                System.Configuration.Configuration config = ConfigurationManager.OpenMappedExeConfiguration(map, ConfigurationUserLevel.None);

                if (throws)
                {
                    ConfigurationErrorsException exception = Assert.Throws<ConfigurationErrorsException>(() => config.AppSettings);
                    if (lockedAttribute is not null)
                    {
                        Assert.Contains($"'{lockedAttribute}'", exception.BareMessage);
                    }
                }
                else
                {
                    Assert.Equal("Overridden", config.AppSettings.Settings["Mode"].Value);
                }
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("lockAttributes='value'")]
        public void InheritedAppSettings_OmittedLockedValueIsPreserved(string locks)
        {
            using (var machine = new TempConfig($"""
                <configuration>
                  <configSections>
                    <section name="appSettings" type="{typeof(AppSettingsSection).AssemblyQualifiedName}" />
                  </configSections>
                  <appSettings>
                    <add key="Mode" value="Locked" lockAttributes="value" />
                  </appSettings>
                </configuration>
                """))
            using (var exe = new TempConfig($"""
                <configuration>
                  <appSettings>
                    <add key="Mode" {locks} />
                  </appSettings>
                </configuration>
                """))
            {
                var map = new ExeConfigurationFileMap
                {
                    MachineConfigFilename = machine.ConfigPath,
                    ExeConfigFilename = exe.ConfigPath
                };
                System.Configuration.Configuration config = ConfigurationManager.OpenMappedExeConfiguration(map, ConfigurationUserLevel.None);
                KeyValueConfigurationElement setting = config.AppSettings.Settings["Mode"];

                Assert.Equal("Locked", setting.Value);
                Assert.True(setting.LockAttributes.Contains("value"));
                Assert.True(setting.LockAttributes.IsReadOnly("value"));
                Assert.Equal(PropertyValueOrigin.Inherited, setting.ElementInformation.Properties["value"].ValueOrigin);
                Assert.Equal(machine.ConfigPath, setting.ElementInformation.Properties["value"].Source);

                config.Save();
                config = ConfigurationManager.OpenMappedExeConfiguration(map, ConfigurationUserLevel.None);
                setting = config.AppSettings.Settings["Mode"];

                Assert.Equal("Locked", setting.Value);
                Assert.True(setting.LockAttributes.IsReadOnly("value"));
                Assert.Equal(PropertyValueOrigin.Inherited, setting.ElementInformation.Properties["value"].ValueOrigin);
                Assert.Throws<ConfigurationErrorsException>(() => setting.Value = "Overridden");
            }
        }

        [Theory]
        [InlineData("lockAttributes='value'")]
        [InlineData("lockAllAttributesExcept='value'")]
        public void AppSettings_SameLevelDuplicateDoesNotInheritLocks(string locks)
        {
            using (var machine = new TempConfig($"""
                <configuration>
                  <configSections>
                    <section name="appSettings" type="{typeof(AppSettingsSection).AssemblyQualifiedName}" />
                  </configSections>
                  <appSettings>
                    <add key="Mode" value="First" {locks} />
                    <add key="Mode" value="Second" />
                  </appSettings>
                </configuration>
                """))
            {
                System.Configuration.Configuration config = ConfigurationManager.OpenMappedMachineConfiguration(
                    new ConfigurationFileMap { MachineConfigFilename = machine.ConfigPath });
                KeyValueConfigurationElement setting = config.AppSettings.Settings["Mode"];

                Assert.Equal("Second", setting.Value);
                Assert.Empty(setting.LockAttributes);
                Assert.Empty(setting.LockAllAttributesExcept);
            }
        }

        [Fact]
        public void InheritedAppSettings_SameLevelDuplicateDoesNotInheritLocalLocks()
        {
            using (var machine = new TempConfig($"""
                <configuration>
                  <configSections>
                    <section name="appSettings" type="{typeof(AppSettingsSection).AssemblyQualifiedName}" />
                  </configSections>
                  <appSettings>
                    <add key="Mode" value="Locked" lockAttributes="value" />
                  </appSettings>
                </configuration>
                """))
            using (var exe = new TempConfig("""
                <configuration>
                  <appSettings>
                    <add key="Mode" lockAllAttributesExcept="value" />
                    <add key="Mode" />
                  </appSettings>
                </configuration>
                """))
            {
                var map = new ExeConfigurationFileMap
                {
                    MachineConfigFilename = machine.ConfigPath,
                    ExeConfigFilename = exe.ConfigPath
                };
                System.Configuration.Configuration config = ConfigurationManager.OpenMappedExeConfiguration(map, ConfigurationUserLevel.None);
                KeyValueConfigurationElement setting = config.AppSettings.Settings["Mode"];

                Assert.Equal("Locked", setting.Value);
                Assert.True(setting.LockAttributes.Contains("value"));
                Assert.Empty(setting.LockAllAttributesExcept);
            }
        }

        [Theory]
        [InlineData(ConfigurationElementCollectionType.AddRemoveClearMap)]
        [InlineData(ConfigurationElementCollectionType.AddRemoveClearMapAlternate)]
        public void AppSettings_FailedReplacementDoesNotRestoreRemovedEntry(ConfigurationElementCollectionType collectionType)
        {
            var parent = new ReplacementCollection(collectionType);
            parent.Add("Mode", "Locked");
            parent["Mode"].LockAttributes.Add("value");

            var child = new ReplacementCollection(collectionType);
            child.Inherit(parent);
            child.Remove("Mode");
            Assert.Empty(child);

            Assert.Throws<ConfigurationErrorsException>(() => child.Replace("Mode", "Overridden"));

            Assert.Empty(child);
            Assert.Null(child["Mode"]);
            Assert.Empty(child.AllKeys);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("name")]
        [InlineData("value")]
        public void AlternateCollection_ReplacementPreservesInheritedAttributeExceptions(string localException)
        {
            var parent = new AlternateCollection();
            var original = new AlternateElement { Name = "Mode", Value = "Locked" };
            original.LockAllAttributesExcept.Add("name");
            parent.Replace(original);

            var child = new AlternateCollection();
            child.Inherit(parent);
            var replacement = new AlternateElement { Name = "Mode" };
            if (localException is not null)
            {
                replacement.LockAllAttributesExcept.Add(localException);
            }
            child.Replace(replacement);

            Assert.Equal("Locked", child["Mode"].Value);
            Assert.Equal(localException is null or "name", child["Mode"].LockAllAttributesExcept.Contains("name"));
            Assert.Throws<ConfigurationErrorsException>(() => child["Mode"].Value = "DirectOverride");
            ConfigurationErrorsException exception = Assert.Throws<ConfigurationErrorsException>(
                () => child.Replace(new AlternateElement { Name = "Mode", Value = "Overridden" }));
            Assert.Contains("'value'", exception.BareMessage);
            Assert.Equal("Locked", child["Mode"].Value);

            var grandchild = new AlternateCollection();
            grandchild.Inherit(child);
            Assert.Throws<ConfigurationErrorsException>(() => grandchild["Mode"].Value = "DirectOverride");
            Assert.Throws<ConfigurationErrorsException>(
                () => grandchild.Replace(new AlternateElement { Name = "Mode", Value = "Overridden" }));
        }

        private sealed class AlternateCollection : ConfigurationElementCollection
        {
            public override ConfigurationElementCollectionType CollectionType =>
                ConfigurationElementCollectionType.AddRemoveClearMapAlternate;

            protected override bool ThrowOnDuplicate => false;

            public new AlternateElement this[string name] => (AlternateElement)BaseGet(name);

            protected override ConfigurationElement CreateNewElement() => new AlternateElement();

            protected override object GetElementKey(ConfigurationElement element) => ((AlternateElement)element).Name;

            public void Inherit(AlternateCollection parent) => Reset(parent);

            public void Replace(AlternateElement element) => BaseAdd(element);
        }

        private sealed class AlternateElement : ConfigurationElement
        {
            [ConfigurationProperty("name", IsKey = true, DefaultValue = "")]
            public string Name
            {
                get => (string)this["name"];
                set => this["name"] = value;
            }

            [ConfigurationProperty("value", DefaultValue = "")]
            public string Value
            {
                get => (string)this["value"];
                set => this["value"] = value;
            }
        }

        private sealed class ReplacementCollection : KeyValueConfigurationCollection
        {
            private readonly ConfigurationElementCollectionType _collectionType;

            public ReplacementCollection(ConfigurationElementCollectionType collectionType)
            {
                _collectionType = collectionType;
            }

            public override ConfigurationElementCollectionType CollectionType => _collectionType;

            public void Inherit(ReplacementCollection parent) => Reset(parent);

            public void Replace(string key, string value)
            {
                var element = new KeyValueConfigurationElement(key, value);
                // BaseAdd reads the key before initializing the element.
                new KeyValueConfigurationCollection().Add(element);
                BaseAdd(element);
            }
        }
#endif

        public static string AppSettingsConfig =
@"<?xml version='1.0' encoding='utf-8' ?>
<appSettings>
  <add key='AppSettingsKey' value='AppSettingsValue'/>
</appSettings>";

        [Fact]
        public void AppSettingsCannotLoadFromConfigSource()
        {
            using (var tempConfig = new TempConfig(TestData.EmptyConfig))
            {
                const string SubDirectory = "Config";
                const string AppConfigFileName = "tempAppConfig.config";
                string tempConfigDirectory = Path.Combine(Path.GetDirectoryName(tempConfig.ConfigPath), SubDirectory);
                using (var tempDirectory = new TempDirectory(tempConfigDirectory))
                {
                    // set configSource and save the config
                    var config = ConfigurationManager.OpenExeConfiguration(tempConfig.ExePath);
                    config.AppSettings.SectionInformation.ConfigSource = Path.Combine(SubDirectory, AppConfigFileName);
                    config.Save();

                    // write temporary appConfig
                    var tempAppConfigPath = Path.Combine(tempConfigDirectory, AppConfigFileName);
                    File.WriteAllText(tempAppConfigPath, AppSettingsConfig);

                    // load config and test the appSettings
                    config = ConfigurationManager.OpenExeConfiguration(tempConfig.ExePath);
                    Assert.NotEmpty(config.AppSettings.Settings);
                    Assert.Equal("AppSettingsValue", config.AppSettings.Settings["AppSettingsKey"].Value);
                }
            }
        }

        public static IEnumerable<object[]> ConfigPaths = new List<object[]>()
        {
            new object[] { @"../Config/foo.config" },
            new object[] { @"..\Config\foo.config" },
            new object[] { @"\Config\foo.config" },
            new object[] { @"/Config/foo.config" },
            new object[] { @"\..\Config\foo.config" },
            new object[] { @"/../Config/foo.config" },
        };

        [Theory]
        [MemberData(nameof(ConfigPaths))]
        public void AppSettingsInvalidConfigSourcePath_Throws(string configPath)
        {
            using (var tempConfig = new TempConfig(TestData.EmptyConfig))
            {
                var config = ConfigurationManager.OpenExeConfiguration(tempConfig.ExePath);
                Assert.ThrowsAny<Exception>(() => config.AppSettings.SectionInformation.ConfigSource = configPath);
            }
        }
    }
}
