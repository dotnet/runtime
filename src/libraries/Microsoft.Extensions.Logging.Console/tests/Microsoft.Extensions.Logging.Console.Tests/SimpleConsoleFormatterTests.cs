// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Microsoft.Extensions.Logging.Test.Console;
using Xunit;

namespace Microsoft.Extensions.Logging.Console.Test
{
    public class SimpleConsoleFormatterTests : ConsoleFormatterTests
    {
        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(LoggerColorBehavior.Default)]
        [InlineData(LoggerColorBehavior.Enabled)]
        [InlineData(LoggerColorBehavior.Disabled)]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/97382", typeof(PlatformDetection), nameof(PlatformDetection.IsWasmThreadingSupported))]
        public void Log_WritingScopes_LogsWithCorrectColorsWhenColorEnabled(LoggerColorBehavior colorBehavior)
        {
            // Arrange
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = ConsoleFormatterNames.Simple },
                new SimpleConsoleFormatterOptions { IncludeScopes = true, ColorBehavior = colorBehavior }
                );
            var logger = t.Logger;
            var sink = t.Sink;
            var id = Guid.NewGuid();
            var scopeMessage = "RequestId: {RequestId}";

            // Act
            using (logger.BeginScope(scopeMessage, id))
            {
                logger.Log(LogLevel.Information, 0, _state, null, _defaultFormatter);
            }

            // Assert
            switch (colorBehavior)
            {
                case LoggerColorBehavior.Enabled:
                    Assert.Equal(2, sink.Writes.Count);
                    var write = sink.Writes[0];
                    Assert.Equal(ConsoleColor.Black, write.BackgroundColor);
                    Assert.Equal(ConsoleColor.DarkGreen, write.ForegroundColor);
                    write = sink.Writes[1];
                    Assert.Equal(TestConsole.DefaultBackgroundColor, write.BackgroundColor);
                    Assert.Equal(TestConsole.DefaultForegroundColor, write.ForegroundColor);
                    break;
                case LoggerColorBehavior.Default:
                case LoggerColorBehavior.Disabled:
                    Assert.Equal(1, sink.Writes.Count);
                    write = sink.Writes[0];
                    Assert.Equal(TestConsole.DefaultBackgroundColor, write.BackgroundColor);
                    Assert.Equal(TestConsole.DefaultForegroundColor, write.ForegroundColor);
                    break;
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public void Log_NoLogScope_DoesNotWriteAnyScopeContentToOutput()
        {
            // Arrange
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = ConsoleFormatterNames.Simple },
                new SimpleConsoleFormatterOptions { IncludeScopes = true, ColorBehavior = LoggerColorBehavior.Enabled }
            );
            var logger = t.Logger;
            var sink = t.Sink;

            // Act
            logger.Log(LogLevel.Warning, 0, _state, null, _defaultFormatter);

            // Assert
            Assert.Equal(2, sink.Writes.Count);
            var write = sink.Writes[0];
            Assert.Equal(ConsoleColor.Black, write.BackgroundColor);
            Assert.Equal(ConsoleColor.Yellow, write.ForegroundColor);
            write = sink.Writes[1];
            Assert.Equal(TestConsole.DefaultBackgroundColor, write.BackgroundColor);
            Assert.Equal(TestConsole.DefaultForegroundColor, write.ForegroundColor);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public void Log_SingleLine_LogsWhenMessageIsNotProvided()
        {
            // Arrange
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = ConsoleFormatterNames.Simple },
                new SimpleConsoleFormatterOptions { SingleLine = true, ColorBehavior = LoggerColorBehavior.Enabled }
            );
            var logger = (ILogger)t.Logger;
            var sink = t.Sink;
            var exception = new InvalidOperationException("Invalid value");

            // Act
            logger.LogCritical(eventId: 0, exception: null, message: null);
            logger.LogCritical(eventId: 0, message: null);
            logger.LogCritical(eventId: 0, message: null, exception: exception);

            // Assert
            Assert.Equal(6, sink.Writes.Count);
            Assert.Equal(
                "crit: test[0]" + " " + "[null]" + Environment.NewLine,
                GetMessage(sink.Writes.GetRange(0 * t.WritesPerMsg, t.WritesPerMsg)));
            Assert.Equal(
                "crit: test[0]" + " " + "[null]" + Environment.NewLine,
                GetMessage(sink.Writes.GetRange(1 * t.WritesPerMsg, t.WritesPerMsg)));

            Assert.Equal(
                "crit: test[0]" + " " + "[null]" + " " + "System.InvalidOperationException: Invalid value" + Environment.NewLine,
                GetMessage(sink.Writes.GetRange(2 * t.WritesPerMsg, t.WritesPerMsg)));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public void Log_SingleLine_LogsWhenBothMessageAndExceptionProvided()
        {
            // Arrange
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = ConsoleFormatterNames.Simple },
                new SimpleConsoleFormatterOptions { SingleLine = true, ColorBehavior = LoggerColorBehavior.Enabled }
            );
            var logger = (ILogger)t.Logger;
            var sink = t.Sink;
            var exception = new InvalidOperationException("Invalid value");

            // Act
            logger.LogCritical(eventId: 0, message: "exception happened");
            logger.LogCritical(eventId: 0, message: "exception happened", exception: exception);

            // Assert
            Assert.Equal(4, sink.Writes.Count);
            Assert.Equal(
                "crit: test[0]" + " " + "exception happened" + Environment.NewLine,
                GetMessage(sink.Writes.GetRange(0 * t.WritesPerMsg, t.WritesPerMsg)));

            Assert.Equal(
                "crit: test[0]" + " " + "exception happened" + " " + "System.InvalidOperationException: Invalid value" + Environment.NewLine,
                GetMessage(sink.Writes.GetRange(1 * t.WritesPerMsg, t.WritesPerMsg)));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData("line1\nline2", new[] { "line1", "line2" })]
        [InlineData("line1\r\nline2", new[] { "line1", "line2" })]
        [InlineData("line1\rline2", new[] { "line1", "line2" })]
        [InlineData("line1\n\rline2", new[] { "line1", "", "line2" })]
        [InlineData("line1\r\r\nline2", new[] { "line1", "", "line2" })]
        [InlineData("line1\u2028mid\u2029line2", new[] { "line1\\u2028mid\\u2029line2" })]
        [InlineData("\r\nline2", new[] { "", "line2" })]
        [InlineData("line1\r", new[] { "line1", "" })]
        [InlineData("line1\r\n", new[] { "line1", "" })]
        public void Log_MultiLine_AllLineBreakVariants_AreNormalizedAndIndented(string payload, string[] expectedLines)
        {
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = ConsoleFormatterNames.Simple },
                new SimpleConsoleFormatterOptions { ColorBehavior = LoggerColorBehavior.Disabled });
            var logger = (ILogger)t.Logger;
            var sink = t.Sink;
            var exception = new Exception("ex1\rex2\nex3\r\nex4\u2028ex5");

            logger.LogInformation(exception, "{Payload}", payload);

            string nl = Environment.NewLine;
            string indent = "      ";
            string expectedMessage = indent + string.Join(nl + indent, expectedLines) + nl;
            string expectedException = indent + string.Join(nl + indent, "System.Exception: ex1", "ex2", "ex3", "ex4\\u2028ex5") + nl;
            string expected = "info: test[0]" + nl + expectedMessage + expectedException;

            Assert.Equal(expected, GetMessage(sink.Writes));
        }
    }
}
