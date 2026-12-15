// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.Runtime.InteropServices.JavaScript.Tests
{
    public class JSInteropMeasureTest : JSInteropTestBase, IAsyncLifetime
    {
        // The interop records a performance.measure entry for every JSImport/JSExport call only when
        // the boot config has devToolsInstrumentation (MSBuild: <WasmDevToolsInstrumentation>true</WasmDevToolsInstrumentation>).
        [Fact]
        public void MeasuresAreRecordedOnlyWhenDevToolsInstrumentationIsEnabled()
        {
            bool enabled = JavaScriptTestHelper.isDevToolsInstrumentationEnabled();

            for (int i = 0; i < 3; i++)
            {
                JavaScriptTestHelper.echo1_Int32(i);
            }

            int count = JavaScriptTestHelper.getInteropMeasureCount();
            if (count < 0)
            {
                return; // this JS engine has no performance.getEntriesByType, so there is nothing to observe
            }

            Assert.Equal(enabled, count > 0);
        }
    }
}
