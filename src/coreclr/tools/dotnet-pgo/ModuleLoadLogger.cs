// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;

namespace Microsoft.Diagnostics.Tools.Pgo
{
    internal class ModuleLoadLogger
    {
        private HashSet<string> _simpleNamesReported = new HashSet<string>();

        public ModuleLoadLogger(Logger logger)
        {
            _logger = logger;
        }

        private Logger _logger;

        [ThreadStatic]
        private static int s_loadFailuresAreErrors;

        public class LoadFailuresAsErrors : IDisposable
        {
            public LoadFailuresAsErrors()
            {
                s_loadFailuresAreErrors++;
            }
            public void Dispose()
            {
                s_loadFailuresAreErrors--;
            }
        }

        public void LogModuleLoadFailure(string simpleName, string filePath)
        {
            if (_simpleNamesReported.Add(simpleName))
            {
                string str = $"Failed to load assembly '{simpleName}' from '{filePath}'";

                if (s_loadFailuresAreErrors != 0 || string.Equals("System.Private.CoreLib", simpleName, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.PrintError(str);
                }
                else
                {
                    Logger.PrintWarning(str);
                }
            }
        }

        public void LogModuleLoadFailure(string simpleName)
        {
            if (_simpleNamesReported.Add(simpleName))
            {
                string str = $"Failed to load assembly '{simpleName}'";

                if (s_loadFailuresAreErrors != 0 || string.Equals("System.Private.CoreLib", simpleName, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.PrintError(str);
                }
                else
                {
                    Logger.PrintWarning(str);
                }
            }
        }

        public void LogModuleLoadSuccess(string simpleName, string filePath)
        {
            _logger.PrintDetailedMessage($"Loaded '{simpleName}' from '{filePath}'");
        }
    }
}
