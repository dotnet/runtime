using System;

// Reports how the runtime sees the local time zone of the browser that runs it.

void WriteTestOutput(string output) => Console.WriteLine($"TestOutput -> {output}");

TimeZoneInfo local = TimeZoneInfo.Local;
WriteTestOutput($"TZ is {Environment.GetEnvironmentVariable("TZ") ?? "<unset>"}");
WriteTestOutput($"Local time zone is {local.Id}");
WriteTestOutput($"Local BaseUtcOffset is {local.BaseUtcOffset}");

return 42;
