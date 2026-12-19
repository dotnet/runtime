## About

`Microsoft.Extensions.Diagnostics.Abstractions` lets libraries configure metrics and distributed tracing while leaving the choice of listeners to the application.

## Key Features

* Register custom metrics listeners and select the instruments they observe.
* Configure activity listeners by source and operation name.

## How to Use

A library can provide an extension method on `IMetricsBuilder` to configure its meters. For example, an order processing library can enable its metrics while excluding a high-volume diagnostic counter.

```csharp
using Microsoft.Extensions.Diagnostics.Metrics;

public static class OrderMetricsExtensions
{
    public static IMetricsBuilder AddOrderMetrics(this IMetricsBuilder builder)
    {
        return builder
            .EnableMetrics("Contoso.Orders")
            .DisableMetrics("Contoso.Orders", instrumentName: "orders.polls");
    }
}
```

The rule for `orders.polls` takes precedence because it specifies both the meter and the instrument. The rules apply to all registered metrics listeners.

An application using [Microsoft.Extensions.Diagnostics](https://www.nuget.org/packages/Microsoft.Extensions.Diagnostics/) can apply these rules when it configures its services.

```csharp
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddMetrics(builder => builder.AddOrderMetrics());
```

These calls configure filtering. To collect measurements, register a metrics listener and start the host.

## Main Types

* `Microsoft.Extensions.Diagnostics.Metrics.IMetricsBuilder`
* `Microsoft.Extensions.Diagnostics.Metrics.IMetricsListener`
* `Microsoft.Extensions.Diagnostics.Metrics.MetricsOptions`
* `Microsoft.Extensions.Diagnostics.Tracing.ITracingBuilder`
* `Microsoft.Extensions.Diagnostics.Tracing.TracingOptions`

## Additional Documentation

* [Metrics API reference](https://learn.microsoft.com/dotnet/api/microsoft.extensions.diagnostics.metrics)
* [Collect metrics in .NET](https://learn.microsoft.com/dotnet/core/diagnostics/metrics-collection)

## Related Packages

* [Microsoft.Extensions.Diagnostics](https://www.nuget.org/packages/Microsoft.Extensions.Diagnostics/)
* [System.Diagnostics.DiagnosticSource](https://www.nuget.org/packages/System.Diagnostics.DiagnosticSource/)

## Feedback & Contributing

Microsoft.Extensions.Diagnostics.Abstractions is released as open source under the [MIT license](https://licenses.nuget.org/MIT). Bug reports and contributions are welcome at [the GitHub repository](https://github.com/dotnet/runtime).
