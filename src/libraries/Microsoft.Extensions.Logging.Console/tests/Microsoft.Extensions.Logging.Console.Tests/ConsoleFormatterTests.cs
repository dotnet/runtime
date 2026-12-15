// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Test.Console;
using Microsoft.Extensions.Options;
using Xunit;

namespace Microsoft.Extensions.Logging.Console.Test
{
    public class ConsoleFormatterTests : ConsoleTestsBase
    {
        protected const string _loggerName = "test";
        protected const string _state = "This is a test, and {curly braces} are just fine!";
        protected readonly Func<object, Exception, string> _defaultFormatter = (state, exception) => state.ToString();

        protected string GetMessage(List<ConsoleContext> contexts)
        {
            return string.Join("", contexts.Select(c => c.Message));
        }

        internal static SetupDisposeHelper SetUp(
            ConsoleLoggerOptions options = null,
            SimpleConsoleFormatterOptions simpleOptions = null,
            ConsoleFormatterOptions systemdOptions = null,
            JsonConsoleFormatterOptions jsonOptions = null,
            string loggerName = _loggerName)
        {
            // Arrange
            var sink = new ConsoleSink();
            var errorSink = new ConsoleSink();
            var console = new TestConsole(sink);
            var errorConsole = new TestConsole(errorSink);
            var bufferMode = options == null ? ConsoleLoggerQueueFullMode.Wait : options.QueueFullMode;
            var maxQueueLength = options == null ? ConsoleLoggerOptions.DefaultMaxQueueLengthValue : options.MaxQueueLength;
            var consoleLoggerProcessor = new TestLoggerProcessor(console, errorConsole, bufferMode, maxQueueLength);

            var formatters = new ConcurrentDictionary<string, ConsoleFormatter>(ConsoleLoggerTest.GetFormatters(simpleOptions, systemdOptions, jsonOptions).ToDictionary(f => f.Name));

            ConsoleFormatter? formatter = null;
            var loggerOptions = options ?? new ConsoleLoggerOptions();
            Func<LogLevel, string> levelAsString;
            int writesPerMsg;
            switch (loggerOptions.FormatterName)
            {
                case ConsoleFormatterNames.Simple:
                    levelAsString = ConsoleLoggerTest.LogLevelAsStringDefault;
                    writesPerMsg = 2;
                    formatter = formatters[ConsoleFormatterNames.Simple];
                    break;
                case ConsoleFormatterNames.Systemd:
                    levelAsString = ConsoleLoggerTest.GetSyslogSeverityString;
                    writesPerMsg = 1;
                    formatter = formatters[ConsoleFormatterNames.Systemd];
                    break;
                case ConsoleFormatterNames.Json:
                    levelAsString = ConsoleLoggerTest.GetJsonLogLevelString;
                    writesPerMsg = 1;
                    formatter = formatters[ConsoleFormatterNames.Json];
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(loggerOptions.FormatterName));
            }
            var logger = new ConsoleLogger(loggerName, consoleLoggerProcessor, formatter, new LoggerExternalScopeProvider(), loggerOptions);

            return new SetupDisposeHelper(logger, sink, errorSink, levelAsString, writesPerMsg, consoleLoggerProcessor);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public void ConsoleLoggerOptions_TimeStampFormat_IsReloaded()
        {
            // Arrange
            var monitor = new TestOptionsMonitor(new ConsoleLoggerOptions() { FormatterName = "NonExistentFormatter" });
            using var loggerProvider = new ConsoleLoggerProvider(monitor, ConsoleLoggerTest.GetFormatters());
            var logger = (ConsoleLogger)loggerProvider.CreateLogger("Name");

            // Act & Assert
            Assert.Equal("NonExistentFormatter", logger.Options.FormatterName);
            Assert.Equal(ConsoleFormatterNames.Simple, logger.Formatter.Name);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [MemberData(nameof(FormatterNames))]
        public void InvalidLogLevel_Throws(string formatterName)
        {
            // Arrange
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = formatterName }
            );
            var logger = (ILogger)t.Logger;

            // Act/Assert
            Assert.Throws<ArgumentOutOfRangeException>(() => logger.Log((LogLevel)8, 0, _state, null, _defaultFormatter));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [MemberData(nameof(FormatterNamesAndLevels))]
        public void NoMessageOrException_Noop(string formatterName, LogLevel level)
        {
            // Arrange
            using var t = SetUp(new ConsoleLoggerOptions { FormatterName = formatterName });
            var levelPrefix = t.GetLevelPrefix(level);
            var logger = t.Logger;
            var sink = t.Sink;
            var ex = new Exception("Exception message" + Environment.NewLine + "with a second line");

            // Act
            Func<object, Exception, string> formatter = (state, exception) => null;
            logger.Log(level, 0, _state, null, formatter);

            // Assert
            Assert.Equal(0, sink.Writes.Count);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [MemberData(nameof(FormatterNamesAndLevels))]
        public void Log_LogsCorrectTimestamp(string formatterName, LogLevel level)
        {
            // Arrange
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = formatterName },
                new SimpleConsoleFormatterOptions { TimestampFormat = "yyyy-MM-ddTHH:mm:sszz ", UseUtcTimestamp = false, ColorBehavior = LoggerColorBehavior.Enabled },
                new ConsoleFormatterOptions { TimestampFormat = "yyyy-MM-ddTHH:mm:sszz ", UseUtcTimestamp = false },
                new JsonConsoleFormatterOptions {
                    TimestampFormat = "yyyy-MM-ddTHH:mm:sszz ",
                    UseUtcTimestamp = false,
                    JsonWriterOptions = new JsonWriterOptions()
                    {
                        // otherwise escapes for timezone formatting from + to \u002b
                        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                        Indented = true
                    }
                });
            var levelPrefix = t.GetLevelPrefix(level);
            var logger = t.Logger;
            var sink = t.Sink;
            var ex = new Exception("Exception message" + Environment.NewLine + "with a second line");

            // Act
            logger.Log(level, 0, _state, ex, _defaultFormatter);

            // Assert
            switch (formatterName)
            {
                case ConsoleFormatterNames.Simple:
                {
                    Assert.Equal(3, sink.Writes.Count);
                    Assert.StartsWith(levelPrefix, sink.Writes[1].Message);
                    Assert.Matches(@"^\d{4}\D\d{2}\D\d{2}\D\d{2}\D\d{2}\D\d{2}\D\d{2}\s$", sink.Writes[0].Message);
                    var parsedDateTime = DateTimeOffset.Parse(sink.Writes[0].Message.Trim());
                    Assert.Equal(DateTimeOffset.Now.Offset, parsedDateTime.Offset);
                }
                break;
                case ConsoleFormatterNames.Systemd:
                {
                    Assert.Single(sink.Writes);
                    Assert.StartsWith(levelPrefix, sink.Writes[0].Message);
                    var regexMatch = Regex.Match(sink.Writes[0].Message, @"^<\d>(\d{4}\D\d{2}\D\d{2}\D\d{2}\D\d{2}\D\d{2}\D\d{2})\s[^\s]");
                    Assert.True(regexMatch.Success);
                    var parsedDateTime = DateTimeOffset.Parse(regexMatch.Groups[1].Value);
                    Assert.Equal(DateTimeOffset.Now.Offset, parsedDateTime.Offset);
                }
                break;
                case ConsoleFormatterNames.Json:
                {
                    Assert.Single(sink.Writes);
                    var regexMatch = Regex.Match(sink.Writes[0].Message, @"(\d{4}\D\d{2}\D\d{2}\D\d{2}\D\d{2}\D\d{2}\D\d{2})");
                    Assert.True(regexMatch.Success, sink.Writes[0].Message);
                    var parsedDateTime = DateTimeOffset.Parse(regexMatch.Groups[1].Value);
                    Assert.Equal(DateTimeOffset.Now.Offset, parsedDateTime.Offset);
                }
                break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(formatterName));
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public void NullFormatterName_Throws()
        {
            // Arrange
            Assert.Throws<ArgumentNullException>(() => new NullNameConsoleFormatter());
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [MemberData(nameof(NonJsonFormatterNames))]
        public void Log_DangerousControlCharacters_AreSanitized(string formatterName)
        {
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = formatterName },
                new SimpleConsoleFormatterOptions { ColorBehavior = LoggerColorBehavior.Disabled },
                new ConsoleFormatterOptions(),
                new JsonConsoleFormatterOptions());
            var logger = (ILogger)t.Logger;
            var sink = t.Sink;

            // ESC, BS, VT, and FF are C0 controls; DEL is U+007F; NEL (U+0085) and CSI (U+009B) are C1 controls;
            // U+2028 and U+2029 are Unicode line/paragraph separators.
            logger.LogInformation("Payload: {Value}", "prefix\u001b[31mtext\u0008\v\f\u007f\u0085\u009b\u2028\u2029end\r\n\tsuffix");

            string output = GetMessage(sink.Writes);
            Assert.DoesNotContain('\u001b', output);
            Assert.DoesNotContain('\u0008', output);
            Assert.DoesNotContain('\v', output);
            Assert.DoesNotContain('\f', output);
            Assert.DoesNotContain('\u007f', output);
            Assert.DoesNotContain('\u0085', output);
            Assert.DoesNotContain('\u009b', output);
            Assert.DoesNotContain('\u2028', output);
            Assert.DoesNotContain('\u2029', output);
            Assert.Contains("\\u001B", output);
            Assert.Contains("\\u0008", output);
            Assert.Contains("\\u000B", output);
            Assert.Contains("\\u000C", output);
            Assert.Contains("\\u007F", output);
            Assert.Contains("\\u0085", output);
            Assert.Contains("\\u009B", output);
            Assert.Contains("\\u2028", output);
            Assert.Contains("\\u2029", output);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [MemberData(nameof(NonJsonFormatterNames))]
        public void Log_FormatCharacters_AreNotEscaped(string formatterName)
        {
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = formatterName },
                new SimpleConsoleFormatterOptions { ColorBehavior = LoggerColorBehavior.Disabled },
                new ConsoleFormatterOptions(),
                new JsonConsoleFormatterOptions());
            var logger = (ILogger)t.Logger;
            var sink = t.Sink;

            // Bidirectional overrides and zero-width characters are spoofing/confusion-class, not terminal
            // escape-sequence vectors, so the console sanitizer intentionally leaves them untouched.
            logger.LogInformation("Payload: {Value}", "prefix\u202e\u200bsuffix");

            string output = GetMessage(sink.Writes);
            Assert.Contains('\u202e', output);
            Assert.Contains('\u200b', output);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [MemberData(nameof(NonJsonFormatterNames))]
        public void Log_SafeWhitespace_IsNotEscaped(string formatterName)
        {
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = formatterName },
                new SimpleConsoleFormatterOptions { ColorBehavior = LoggerColorBehavior.Disabled },
                new ConsoleFormatterOptions(),
                new JsonConsoleFormatterOptions());
            var logger = (ILogger)t.Logger;
            var sink = t.Sink;

            logger.LogInformation("col1\tcol2");
            logger.LogInformation("Line1\nLine2\tIndented");

            string output = GetMessage(sink.Writes);
            Assert.DoesNotContain("\\u000A", output);
            Assert.DoesNotContain("\\u0009", output);
            Assert.Contains("col1\tcol2", output);
            Assert.Contains("Line2\tIndented", output);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(ConsoleFormatterNames.Json, false)]
        [InlineData(ConsoleFormatterNames.Json, true)]
        public void Log_Json_ControlAndFormatCharacters_EscapedByWriter(string formatterName, bool useRelaxedJsonEscaping)
        {
            string category = "Cat\r\neg\rory\n\u001b\u0085\u2028\u2029";
            string scopeValue = "s1\r\ns2\rs3\ns4\v\f\u007f\u0085\u009b\u2028\u2029\u001b";
            string payloadValue = "prefix\0\u0008\t\n\v\f\r\r\n\u001b[31mtext\u007f\u0085\u009b\u2028\u2029\u202Esuffix";
            var exception = new Exception("ex1\rex2\nex3\r\nex4\u001b\u0085\u2028\u2029");

            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = formatterName },
                new SimpleConsoleFormatterOptions(),
                new ConsoleFormatterOptions(),
                new JsonConsoleFormatterOptions
                {
                    IncludeScopes = true,
                    JsonWriterOptions = new JsonWriterOptions
                    {
                        Encoder = useRelaxedJsonEscaping ? JavaScriptEncoder.UnsafeRelaxedJsonEscaping : null
                    }
                },
                loggerName: category);
            var logger = (ILogger)t.Logger;
            var sink = t.Sink;

            using (logger.BeginScope("Scope: {Scope}", scopeValue))
            {
                logger.LogInformation(exception, "Payload: {Value}", payloadValue);
            }

            string output = GetMessage(sink.Writes);
            Assert.EndsWith(Environment.NewLine, output);
            string jsonLine = output.Substring(0, output.Length - Environment.NewLine.Length);

            foreach (char unescaped in new[] { '\0', '\u0008', '\t', '\n', '\v', '\f', '\r', '\u001b', '\u007f', '\u0085', '\u009b', '\u2028', '\u2029' })
            {
                Assert.DoesNotContain(unescaped, jsonLine);
            }

            if (useRelaxedJsonEscaping)
            {
                Assert.Contains('\u202E', jsonLine);
            }
            else
            {
                Assert.DoesNotContain('\u202E', jsonLine);
            }

            using JsonDocument doc = JsonDocument.Parse(jsonLine);
            JsonElement root = doc.RootElement;
            Assert.Equal(category, root.GetProperty("Category").GetString());
            Assert.Equal($"Payload: {payloadValue}", root.GetProperty("Message").GetString());
            Assert.Equal(exception.ToString(), root.GetProperty("Exception").GetString());
            Assert.Equal($"Scope: {scopeValue}", root.GetProperty("Scopes")[0].GetProperty("Message").GetString());
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(ConsoleFormatterNames.Simple, "\n", " ")]
        [InlineData(ConsoleFormatterNames.Simple, "\r\n", " ")]
        [InlineData(ConsoleFormatterNames.Simple, "\r", " ")]
        [InlineData(ConsoleFormatterNames.Simple, "\n\r", "  ")]
        [InlineData(ConsoleFormatterNames.Simple, "\r\r\n", "  ")]
        [InlineData(ConsoleFormatterNames.Systemd, "\n", " ")]
        [InlineData(ConsoleFormatterNames.Systemd, "\r\n", " ")]
        [InlineData(ConsoleFormatterNames.Systemd, "\r", " ")]
        [InlineData(ConsoleFormatterNames.Systemd, "\n\r", "  ")]
        [InlineData(ConsoleFormatterNames.Systemd, "\r\r\n", "  ")]
        public void Log_SingleLineAndSystemd_AllLineBreakVariants_AreReplacedWithSpaces(string formatterName, string lineBreak, string expectedReplacement)
        {
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = formatterName },
                new SimpleConsoleFormatterOptions { ColorBehavior = LoggerColorBehavior.Disabled, SingleLine = true },
                new ConsoleFormatterOptions());
            var logger = (ILogger)t.Logger;
            var sink = t.Sink;
            var exception = new Exception($"ex1{lineBreak}ex2");

            logger.LogInformation(exception, "{Payload}", $"before{lineBreak}after");

            string prefix = formatterName == ConsoleFormatterNames.Systemd ? "<6>test[0]" : "info: test[0]";
            string expected = $"{prefix} before{expectedReplacement}after System.Exception: ex1{expectedReplacement}ex2{Environment.NewLine}";

            Assert.Equal(expected, GetMessage(sink.Writes));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(ConsoleFormatterNames.Simple, false)]
        [InlineData(ConsoleFormatterNames.Simple, true)]
        [InlineData(ConsoleFormatterNames.Systemd, false)]
        public void Log_ScopesAndCategory_LineBreaksAndControlCharacters_AreSanitized(string formatterName, bool singleLine)
        {
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = formatterName },
                new SimpleConsoleFormatterOptions { ColorBehavior = LoggerColorBehavior.Disabled, IncludeScopes = true, SingleLine = singleLine },
                new ConsoleFormatterOptions { IncludeScopes = true },
                loggerName: "My\r\nCat\regory\nName\u001b[31m");
            var logger = (ILogger)t.Logger;
            var sink = t.Sink;
            string longSuffix = new string('x', 300);

            using (logger.BeginScope("Tenant: {Tenant}", "acme\r\npart2\rpart3\nline\u2028sep\u2029par"))
            using (logger.BeginScope(new CustomToStringScope($"custom\rscope\n{longSuffix}\u001b")))
            using (logger.BeginScope(new CustomToStringScope(null)))
            {
                logger.LogInformation("Hello");
            }

            string nl = Environment.NewLine;
            string sanitizedCategory = "My Cat egory Name\\u001B[31m";
            string sanitizedScopes = $"Tenant: acme part2 part3 line\\u2028sep\\u2029par => custom scope {longSuffix}\\u001B => ";
            string expected = formatterName == ConsoleFormatterNames.Systemd
                ? $"<6>{sanitizedCategory}[0] => {sanitizedScopes} Hello{nl}"
                : singleLine
                    ? $"info: {sanitizedCategory}[0] => {sanitizedScopes} Hello{nl}"
                    : $"info: {sanitizedCategory}[0]{nl}      => {sanitizedScopes}{nl}      Hello{nl}";

            Assert.Equal(expected, GetMessage(sink.Writes));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(ConsoleFormatterNames.Simple, false)]
        [InlineData(ConsoleFormatterNames.Simple, true)]
        [InlineData(ConsoleFormatterNames.Systemd, false)]
        public void LogRecords_BufferedLogRecord_LineBreaksAndControlCharacters_AreSanitized(string formatterName, bool singleLine)
        {
            using var t = SetUp(
                new ConsoleLoggerOptions { FormatterName = formatterName },
                new SimpleConsoleFormatterOptions { ColorBehavior = LoggerColorBehavior.Disabled, SingleLine = singleLine },
                new ConsoleFormatterOptions(),
                loggerName: "Buf\r\nCat\rName");
            var logger = t.Logger;
            var sink = t.Sink;

            logger.LogRecords(new[]
            {
                new TestBufferedLogRecord(LogLevel.Information, new EventId(7), "msg1\rmsg2\nmsg3\r\nmsg4\u001b", "ex1\rex2\nex3")
            });

            string nl = Environment.NewLine;
            string expected = formatterName == ConsoleFormatterNames.Systemd
                ? $"<6>Buf Cat Name[7] msg1 msg2 msg3 msg4\\u001B ex1 ex2 ex3{nl}"
                : singleLine
                    ? $"info: Buf Cat Name[7] msg1 msg2 msg3 msg4\\u001B ex1 ex2 ex3{nl}"
                    : $"info: Buf Cat Name[7]{nl}      msg1{nl}      msg2{nl}      msg3{nl}      msg4\\u001B{nl}      ex1{nl}      ex2{nl}      ex3{nl}";

            Assert.Equal(expected, GetMessage(sink.Writes));
        }

        private sealed class CustomToStringScope
        {
            private readonly string _value;

            public CustomToStringScope(string value) => _value = value;

            public override string ToString() => _value;
        }

        private sealed class TestBufferedLogRecord : BufferedLogRecord
        {
            public TestBufferedLogRecord(LogLevel logLevel, EventId eventId, string formattedMessage, string exception)
            {
                LogLevel = logLevel;
                EventId = eventId;
                FormattedMessage = formattedMessage;
                Exception = exception;
                Timestamp = DateTimeOffset.UtcNow;
            }

            public override LogLevel LogLevel { get; }
            public override EventId EventId { get; }
            public override string FormattedMessage { get; }
            public override string Exception { get; }
            public override DateTimeOffset Timestamp { get; }
        }

        private class NullNameConsoleFormatter : ConsoleFormatter
        {
            public NullNameConsoleFormatter() : base(null) { }
            public override void Write<TState>(in LogEntry<TState> logEntry, IExternalScopeProvider scopeProvider, TextWriter textWriter) { }
        }

        public static TheoryData<string, LogLevel> FormatterNamesAndLevels
        {
            get
            {
                var data = new TheoryData<string, LogLevel>();
                foreach (LogLevel level in Enum.GetValues(typeof(LogLevel)))
                {
                    if (level == LogLevel.None)
                    {
                        continue;
                    }
                    data.Add(ConsoleFormatterNames.Simple, level);
                    data.Add(ConsoleFormatterNames.Systemd, level);
                    data.Add(ConsoleFormatterNames.Json, level);
                }
                return data;
            }
        }

        public static TheoryData<string> FormatterNames
        {
            get
            {
                var data = new TheoryData<string>();
                data.Add(ConsoleFormatterNames.Simple);
                data.Add(ConsoleFormatterNames.Systemd);
                data.Add(ConsoleFormatterNames.Json);
                return data;
            }
        }

        public static TheoryData<string> NonJsonFormatterNames
        {
            get
            {
                var data = new TheoryData<string>();
                data.Add(ConsoleFormatterNames.Simple);
                data.Add(ConsoleFormatterNames.Systemd);
                return data;
            }
        }

        public static TheoryData<LogLevel> Levels
        {
            get
            {
                var data = new TheoryData<LogLevel>();
                foreach (LogLevel value in Enum.GetValues(typeof(LogLevel)))
                {
                    data.Add(value);
                }
                return data;
            }
        }

    }

    public class TestFormatter : ConsoleFormatter, IDisposable
    {
        private IDisposable _optionsReloadToken;

        public TestFormatter(IOptionsMonitor<SimpleConsoleFormatterOptions> options)
            : base ("TestFormatter")
        {
            FormatterOptions = options.CurrentValue;
            ReloadLoggerOptions(options.CurrentValue);
            _optionsReloadToken = options.OnChange(ReloadLoggerOptions);
        }

        private void ReloadLoggerOptions(SimpleConsoleFormatterOptions options)
        {
            FormatterOptions = options;
        }

        public void Dispose()
        {
            _optionsReloadToken?.Dispose();
        }

        internal SimpleConsoleFormatterOptions FormatterOptions { get; set; }
        public override void Write<TState>(in LogEntry<TState> logEntry, IExternalScopeProvider scopeProvider, TextWriter textWriter)
        {
            ;
        }
    }

    public class ConsoleControlCharacterSanitizerTests
    {
        [Fact]
        public void WriteSanitized_AllBmpCharacters_EscapesControlsReplacesCrLfAndPreservesOthers()
        {
            var writer = new StringWriter();

            for (int codePoint = 0; codePoint <= char.MaxValue; codePoint++)
            {
                writer.GetStringBuilder().Clear();
                char c = (char)codePoint;
                string input = new string(c, 1);

                ConsoleControlCharacterSanitizer.WriteSanitized(writer, input, "<NL>");
                string actual = writer.ToString();

                string expected = c switch
                {
                    '\r' or '\n' => "<NL>",
                    '\t' => "\t",
                    <= '\u001F' or (>= '\u007F' and <= '\u009F') or '\u2028' or '\u2029' => $"\\u{codePoint:X4}",
                    _ => input
                };

                Assert.Equal(expected, actual);
            }
        }

        [Theory]
        [InlineData(60)]
        [InlineData(256)]
        [InlineData(300)]
        public void WriteSanitized_BufferGrowth_PreservesAllOutput(int count)
        {
            var writer = new StringWriter();

            ConsoleControlCharacterSanitizer.WriteSanitized(writer, null, " ");
            ConsoleControlCharacterSanitizer.WriteSanitized(writer, string.Empty, " ");
            Assert.Equal(string.Empty, writer.ToString());

            string controlInput = new string('\u001b', count);
            ConsoleControlCharacterSanitizer.WriteSanitized(writer, controlInput, " ");
            Assert.Equal(string.Concat(Enumerable.Repeat("\\u001B", count)), writer.ToString());

            writer.GetStringBuilder().Clear();
            string multiLineInput = new string('\n', count);
            ConsoleControlCharacterSanitizer.WriteSanitized(writer, multiLineInput, "\n      ");
            Assert.Equal(string.Concat(Enumerable.Repeat("\n      ", count)), writer.ToString());
        }

        [Theory]
        [InlineData('\u0000', "\\u0000")]
        [InlineData('\t', "\t")]
        [InlineData('\n', "<NL>")]
        [InlineData('\r', "<NL>")]
        [InlineData('\u001b', "\\u001B")]
        [InlineData('\u007f', "\\u007F")]
        [InlineData('\u0085', "\\u0085")]
        [InlineData('\u2028', "\\u2028")]
        [InlineData('\u2029', "\\u2029")]
        public void WriteSanitized_VectorLaneBoundariesAndNonAsciiSurrogates_MatchExpectedOutput(char target, string expectedTarget)
        {
            var writer = new StringWriter();
            int[] positions = { 0, 7, 8, 15, 16, 31, 32, 63 };

            foreach (int pos in positions)
            {
                char[] asciiBuffer = new string('a', 64).ToCharArray();
                asciiBuffer[pos] = target;
                writer.GetStringBuilder().Clear();
                ConsoleControlCharacterSanitizer.WriteSanitized(writer, new string(asciiBuffer), "<NL>");
                Assert.Equal(new string('a', pos) + expectedTarget + new string('a', 63 - pos), writer.ToString());

                string prefix = new string('ž', pos) + "😀";
                string suffix = new string('ž', 63 - pos);
                writer.GetStringBuilder().Clear();
                ConsoleControlCharacterSanitizer.WriteSanitized(writer, prefix + target + suffix, "<NL>");
                Assert.Equal(prefix + expectedTarget + suffix, writer.ToString());
            }
        }
    }
}
