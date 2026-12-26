// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;
using Xunit;

namespace System.Diagnostics.Tests
{
    public class ActivitySourceTests : IDisposable
    {
        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [SkipOnTargetFramework(TargetFrameworkMonikers.NetFramework, "RemoteExecutor runtime configuration options require .NET Core")]
        [InlineData(false)]
        [InlineData(true)]
        public void IsSupportedSwitch(bool enabled)
        {
            RemoteInvokeOptions options = new();
            options.RuntimeConfigurationOptions.Add("System.Diagnostics.ActivitySource.IsSupported", enabled);

            RemoteExecutor.Invoke(static value =>
            {
                bool expected = bool.Parse(value);
                using ActivitySource source = new("switch-test", "1.0");
                int filtersEvaluated = 0;
                int activitiesStarted = 0;
                using ActivityListener listener = new()
                {
                    ShouldListenTo = source =>
                    {
                        filtersEvaluated++;
                        return source.Name is "switch-test" or "";
                    },
                    Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                    ActivityStarted = _ => activitiesStarted++,
                };
                ActivitySource.AddActivityListener(listener);
                listener.RefreshSources();
                Assert.Equal(expected, filtersEvaluated > 0);
                Assert.Equal(expected, source.HasListeners());
                Assert.Equal("1.0", source.Version);
                Assert.Throws<ArgumentNullException>("listener", () => ActivitySource.AddActivityListener(null!));

                using (Activity? activity = source.StartActivity("sampled"))
                {
                    Assert.Equal(expected, activity is not null);
                }

                using Activity manual = new Activity("manual").Start();
                Assert.Same(manual, Activity.Current);
                Assert.Equal(expected ? 2 : 0, activitiesStarted);
            }, enabled.ToString(), options).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestConstruction()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource as1 = new ActivitySource("Source1");
                Assert.Equal("Source1", as1.Name);
                Assert.Equal(String.Empty, as1.Version);
                Assert.False(as1.HasListeners());
                Assert.Null(as1.Tags);
                Assert.Null(as1.TelemetrySchemaUrl);
                ActivitySourceOptions options = new ActivitySourceOptions("Source1");
                using ActivitySource as1_1 = new ActivitySource(options);
                Assert.Equal("Source1", as1_1.Name);
                Assert.Equal(String.Empty, as1_1.Version);
                Assert.False(as1_1.HasListeners());
                Assert.Null(as1_1.Tags);
                Assert.Null(as1_1.TelemetrySchemaUrl);

                using ActivitySource as2 =  new ActivitySource("Source2", "1.1.1.2");
                Assert.Equal("Source2", as2.Name);
                Assert.Equal("1.1.1.2", as2.Version);
                Assert.False(as2.HasListeners());
                Assert.Null(as2.Tags);
                Assert.Null(as2.TelemetrySchemaUrl);
                options = new ActivitySourceOptions("Source2");
                options.Version = "1.1.1.2";
                using ActivitySource as2_2 =  new ActivitySource(options);
                Assert.Equal("Source2", as2_2.Name);
                Assert.Equal("1.1.1.2", as2_2.Version);
                Assert.False(as2_2.HasListeners());
                Assert.Null(as2_2.Tags);
                Assert.Null(as2_2.TelemetrySchemaUrl);

                using ActivitySource as3 =  new ActivitySource("Source3", "1.1.1.3", new TagList { { "key3", "value3" }, { "key2", "value2" }, { "key1", "value1" } });
                Assert.Equal("Source3", as3.Name);
                Assert.Equal("1.1.1.3", as3.Version);
                Assert.False(as3.HasListeners());
                // Ensure the tags are sorted by key.
                Assert.Equal(new TagList  { { "key1", "value1" }, { "key2", "value2" }, { "key3", "value3" } }, as3.Tags);
                Assert.Null(as3.TelemetrySchemaUrl);
                options = new ActivitySourceOptions("Source3");
                options.Version = "1.1.1.3";
                options.Tags = new TagList { { "key3", "value3" }, { "key2", "value2" }, { "key1", "value1" } };
                using ActivitySource as3_3 =  new ActivitySource(options);
                Assert.Equal("Source3", as3_3.Name);
                Assert.Equal("1.1.1.3", as3_3.Version);
                Assert.False(as3_3.HasListeners());
                Assert.Equal(new TagList  { { "key1", "value1" }, { "key2", "value2" }, { "key3", "value3" } }, as3_3.Tags);
                Assert.Null(as3_3.TelemetrySchemaUrl);

                using ActivitySource as4 =  new ActivitySource("Source4", "1.1.1.4", new TagList { { "key4", "value4" }, { "key3", "value3" }, { "key2", "value2" }, { "key1", "value1" } });
                Assert.Equal("Source4", as4.Name);
                Assert.Equal("1.1.1.4", as4.Version);
                Assert.False(as4.HasListeners());
                Assert.Equal(new TagList  { { "key1", "value1" }, { "key2", "value2" }, { "key3", "value3" }, { "key4", "value4" } }, as4.Tags);
                Assert.Null(as4.TelemetrySchemaUrl);
                options = new ActivitySourceOptions("Source4");
                options.Version = "1.1.1.4";
                options.Tags = new TagList { { "key4", "value4" }, { "key3", "value3" }, { "key2", "value2" }, { "key1", "value1" } };
                options.TelemetrySchemaUrl = "https://example.com/schema";
                using ActivitySource as4_4 =  new ActivitySource(options);
                Assert.Equal("Source4", as4_4.Name);
                Assert.Equal("1.1.1.4", as4_4.Version);
                Assert.False(as4_4.HasListeners());
                Assert.Equal(new TagList  { { "key1", "value1" }, { "key2", "value2" }, { "key3", "value3" }, { "key4", "value4" } }, as4_4.Tags);
                Assert.Equal("https://example.com/schema", as4_4.TelemetrySchemaUrl);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestRefreshSourcesUpdatesListenerState()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource source = new ActivitySource("ListenerUpdateSource");
                Assert.False(source.HasListeners());

                int shouldListen = 1;
                int startedCount = 0;
                int stoppedCount = 0;

                using ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = activitySource => Volatile.Read(ref shouldListen) != 0 && object.ReferenceEquals(source, activitySource),
                    ActivityStarted = _ => startedCount++,
                    ActivityStopped = _ => stoppedCount++,
                    Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllDataAndRecorded,
                };

                Parallel.For(0, 16, _ => listener.RefreshSources());
                Assert.True(source.HasListeners());
                using (Activity? activity = source.StartActivity("enabled"))
                {
                    Assert.NotNull(activity);
                    Assert.Equal(1, startedCount);
                    Assert.Equal(0, stoppedCount);
                }

                Assert.Equal(1, startedCount);
                Assert.Equal(1, stoppedCount);

                Volatile.Write(ref shouldListen, 0);
                Parallel.For(0, 16, _ => listener.RefreshSources());
                Assert.False(source.HasListeners());
                Assert.Null(source.StartActivity("disabled"));
                Assert.Equal(1, startedCount);
                Assert.Equal(1, stoppedCount);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestRefreshSourcesOnDisposedListenerIsNoOp()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource source = new ActivitySource("RefreshAfterDisposeSource");

                ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = activitySource => object.ReferenceEquals(source, activitySource),
                    Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllDataAndRecorded,
                };

                listener.RefreshSources();
                Assert.True(source.HasListeners());

                listener.Dispose();
                Assert.False(source.HasListeners());

                listener.RefreshSources();
                Assert.False(source.HasListeners());
                Assert.Null(source.StartActivity("after-dispose"));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestDisposedSourceCannotBeResubscribed()
        {
            RemoteExecutor.Invoke(() => {
                using (ActivitySource source = new ActivitySource("DisposeRaceSource_AddActivityListener"))
                using (ActivityListener listener = new ActivityListener())
                {
                    listener.ShouldListenTo = activitySource =>
                    {
                        if (object.ReferenceEquals(source, activitySource))
                        {
                            source.Dispose();
                            return true;
                        }

                        return false;
                    };
                    listener.SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllDataAndRecorded;
                    listener.Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded;

                    ActivitySource.AddActivityListener(listener);

                    Assert.False(source.HasListeners());
                    Assert.Null(source.StartActivity("disposed"));
                }

                using (ActivitySource source = new ActivitySource("DisposeRaceSource_RefreshSources"))
                using (ActivityListener listener = new ActivityListener())
                {
                    listener.ShouldListenTo = activitySource =>
                    {
                        if (object.ReferenceEquals(source, activitySource))
                        {
                            source.Dispose();
                            return true;
                        }

                        return false;
                    };
                    listener.SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllDataAndRecorded;
                    listener.Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded;

                    listener.RefreshSources();

                    Assert.False(source.HasListeners());
                    Assert.Null(source.StartActivity("disposed"));
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestRefreshSourcesLosesRaceWithConcurrentDispose()
        {
            RemoteExecutor.Invoke(() =>
            {
                TimeSpan timeout = TimeSpan.FromSeconds(30);
                using ActivitySource source = new ActivitySource("RefreshDisposeRaceSource");

                using ManualResetEventSlim insideShouldListenTo = new ManualResetEventSlim();
                using ManualResetEventSlim disposeFinished = new ManualResetEventSlim();

                ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = activitySource =>
                    {
                        if (ReferenceEquals(source, activitySource))
                        {
                            insideShouldListenTo.Set();
                            // Block phase 1 until the main thread has fully disposed the listener.
                            Assert.True(disposeFinished.Wait(timeout), "Predicate timed out waiting for main thread to dispose the listener.");
                            return true;
                        }
                        return false;
                    },
                    Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllDataAndRecorded,
                };

                Task refresher = Task.Run(() => listener.RefreshSources());

                Assert.True(insideShouldListenTo.Wait(timeout), "Timed out waiting for ShouldListenTo to be entered.");
                listener.Dispose();
                disposeFinished.Set();

                Assert.True(refresher.Wait(timeout), "RefreshSources task did not complete within timeout.");

                Assert.False(source.HasListeners());
                Assert.Null(source.StartActivity("after-dispose-during-refresh"));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestAddActivityListenerLosesRaceWithConcurrentDispose()
        {
            RemoteExecutor.Invoke(() =>
            {
                TimeSpan timeout = TimeSpan.FromSeconds(30);
                using ActivitySource source = new ActivitySource("AddListenerDisposeRaceSource");

                using ManualResetEventSlim insideShouldListenTo = new ManualResetEventSlim();
                using ManualResetEventSlim disposeFinished = new ManualResetEventSlim();

                ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = activitySource =>
                    {
                        if (ReferenceEquals(source, activitySource))
                        {
                            insideShouldListenTo.Set();
                            Assert.True(disposeFinished.Wait(timeout), "Predicate timed out waiting for main thread to dispose the listener.");
                            return true;
                        }
                        return false;
                    },
                    Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllDataAndRecorded,
                };

                Task adder = Task.Run(() => ActivitySource.AddActivityListener(listener));

                Assert.True(insideShouldListenTo.Wait(timeout), "Timed out waiting for ShouldListenTo to be entered.");
                listener.Dispose();
                disposeFinished.Set();

                Assert.True(adder.Wait(timeout), "AddActivityListener task did not complete within timeout.");

                Assert.False(source.HasListeners());
                Assert.Null(source.StartActivity("after-dispose-during-add"));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestActivitySourceCtorLosesRaceWithConcurrentListenerDispose()
        {
            RemoteExecutor.Invoke(() =>
            {
                TimeSpan timeout = TimeSpan.FromSeconds(30);
                using ManualResetEventSlim insideShouldListenTo = new ManualResetEventSlim();
                using ManualResetEventSlim disposeFinished = new ManualResetEventSlim();

                ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = activitySource =>
                    {
                        if (activitySource.Name == "CtorDisposeRaceSource")
                        {
                            insideShouldListenTo.Set();
                            Assert.True(disposeFinished.Wait(timeout), "Predicate timed out waiting for main thread to dispose the listener.");
                            return true;
                        }
                        return false;
                    },
                    Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllDataAndRecorded,
                };

                ActivitySource.AddActivityListener(listener);

                ActivitySource? source = null;
                Task ctor = Task.Run(() => source = new ActivitySource("CtorDisposeRaceSource"));

                Assert.True(insideShouldListenTo.Wait(timeout), "Timed out waiting for ShouldListenTo to be entered.");
                listener.Dispose();
                disposeFinished.Set();

                Assert.True(ctor.Wait(timeout), "ActivitySource constructor task did not complete within timeout.");

                Assert.NotNull(source);
                Assert.False(source!.HasListeners());
                Assert.Null(source.StartActivity("after-dispose-during-ctor"));

                source.Dispose();
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestRefreshSourcesRethrowsSinglePredicateThrowAfterCompletingWalk()
        {
            RemoteExecutor.Invoke(() =>
            {
                using ActivitySource throwingSource = new ActivitySource("RefreshThrowing.Single.Throwing");
                using ActivitySource matchedSource = new ActivitySource("RefreshThrowing.Single.Matched");

                using ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = src =>
                    {
                        if (src.Name == "RefreshThrowing.Single.Throwing")
                        {
                            throw new InvalidOperationException("boom");
                        }
                        return src.Name == "RefreshThrowing.Single.Matched";
                    },
                    Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllDataAndRecorded,
                };

                InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => listener.RefreshSources());
                Assert.Equal("boom", ex.Message);

                // The throw must not abort the iteration: the non-throwing source still got attached.
                Assert.True(matchedSource.HasListeners());
                Assert.False(throwingSource.HasListeners());
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestRefreshSourcesAggregatesMultiplePredicateThrows()
        {
            RemoteExecutor.Invoke(() =>
            {
                using ActivitySource throwingA = new ActivitySource("RefreshThrowing.Aggregate.A");
                using ActivitySource throwingB = new ActivitySource("RefreshThrowing.Aggregate.B");
                using ActivitySource matchedSource = new ActivitySource("RefreshThrowing.Aggregate.Matched");

                using ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = src => src.Name switch
                    {
                        "RefreshThrowing.Aggregate.A" => throw new InvalidOperationException("boom-A"),
                        "RefreshThrowing.Aggregate.B" => throw new ArgumentException("boom-B"),
                        "RefreshThrowing.Aggregate.Matched" => true,
                        _ => false,
                    },
                    Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllDataAndRecorded,
                };

                AggregateException ex = Assert.Throws<AggregateException>(() => listener.RefreshSources());
                Assert.Equal(2, ex.InnerExceptions.Count);
                Assert.Contains(ex.InnerExceptions, e => e is InvalidOperationException { Message: "boom-A" });
                Assert.Contains(ex.InnerExceptions, e => e is ArgumentException { Message: "boom-B" });

                Assert.True(matchedSource.HasListeners());
                Assert.False(throwingA.HasListeners());
                Assert.False(throwingB.HasListeners());
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestRefreshSourcesPredicateThrowDoesNotDetachPriorAttachment()
        {
            RemoteExecutor.Invoke(() =>
            {
                using ActivitySource source = new ActivitySource("RefreshThrowing.NoDetach.Source");

                bool throwOnNextEvaluation = false;
                using ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = src =>
                    {
                        if (src.Name != "RefreshThrowing.NoDetach.Source")
                        {
                            return false;
                        }
                        if (Volatile.Read(ref throwOnNextEvaluation))
                        {
                            throw new InvalidOperationException("boom-after-attach");
                        }
                        return true;
                    },
                    Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllDataAndRecorded,
                };

                listener.RefreshSources();
                Assert.True(source.HasListeners());

                Volatile.Write(ref throwOnNextEvaluation, true);
                Assert.Throws<InvalidOperationException>(() => listener.RefreshSources());

                // The throw left the source's attachment state alone, so the listener is still attached.
                Assert.True(source.HasListeners());
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestStartActivityWithNoListener()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource aSource =  new ActivitySource("SourceActivity");
                Assert.Equal("SourceActivity", aSource.Name);
                Assert.Equal(string.Empty, aSource.Version);
                Assert.False(aSource.HasListeners());

                Activity current = Activity.Current;

                // no listeners, we should get null activity.
                using Activity a1 = aSource.StartActivity("a1");
                Assert.Null(a1);
                Assert.Equal(Activity.Current, current);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestActivityWithListenerNoActivityCreate()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource aSource =  new ActivitySource("SourceActivityListener");
                Assert.False(aSource.HasListeners());

                using ActivityListener listener = new ActivityListener();
                listener.ActivityStarted = activity => Assert.NotNull(activity);
                listener.ActivityStopped = activity => Assert.NotNull(activity);
                listener.ShouldListenTo = (activitySource) => object.ReferenceEquals(aSource, activitySource);
                listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.None;
                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.None;

                ActivitySource.AddActivityListener(listener);
                Assert.True(aSource.HasListeners());

                // The listener is not allowing to create a new Activity.
                Assert.Null(aSource.StartActivity("nullActivity"));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestActivityWithListenerActivityCreateAndAllDataRequested()
        {
            RemoteExecutor.Invoke(() => {
                using (ActivitySource aSource = new ActivitySource("SourceActivityListener"))
                {
                    int counter = 0;
                    Assert.False(aSource.HasListeners());

                    using ActivityListener listener = new ActivityListener();
                    listener.ActivityStarted = activity => counter++;
                    listener.ActivityStopped = activity => counter--;
                    listener.ShouldListenTo = (activitySource) => object.ReferenceEquals(aSource, activitySource);
                    listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.AllDataAndRecorded;
                    listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllDataAndRecorded;

                    ActivitySource.AddActivityListener(listener);

                    Assert.True(aSource.HasListeners());

                    using (Activity activity = aSource.StartActivity("AllDataRequestedActivity"))
                    {
                        Assert.NotNull(activity);
                        Assert.True(activity.IsAllDataRequested);
                        Assert.Equal(1, counter);

                        Assert.Equal(0, activity.Tags.Count());
                        Assert.Equal(0, activity.Baggage.Count());

                        Assert.True(object.ReferenceEquals(activity, activity.AddTag("key", "value")));
                        Assert.True(object.ReferenceEquals(activity, activity.AddBaggage("key", "value")));

                        Assert.Equal(1, activity.Tags.Count());
                        Assert.Equal(1, activity.Baggage.Count());

                        using (Activity activity1 = aSource.StartActivity("AllDataRequestedActivity1"))
                        {
                            Assert.NotNull(activity1);
                            Assert.True(activity1.IsAllDataRequested);
                            Assert.Equal(2, counter);

                            Assert.Equal(0, activity1.Links.Count());
                            Assert.Equal(0, activity1.Events.Count());
                            Assert.True(object.ReferenceEquals(activity1, activity1.AddEvent(new ActivityEvent("e1"))));
                            Assert.Equal(1, activity1.Events.Count());
                        }
                        Assert.Equal(1, counter);
                    }

                    Assert.Equal(0, counter);
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestActivityTriggeringCallerMemberNameAttribute()
        {
            RemoteExecutor.Invoke(() => {
                using (ActivitySource aSource = new ActivitySource("SourceActivityTriggeringCallerMemberNameAttribute"))
                {
                    using ActivityListener listener = new ActivityListener();
                    listener.ShouldListenTo = (activitySource) => object.ReferenceEquals(aSource, activitySource);
                    listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllData;

                    ActivitySource.AddActivityListener(listener);

                    string methodName = MethodBase.GetCurrentMethod().Name;

                    using (Activity activity = aSource.StartActivity()) // passing default name should trigger CallerMemberName attribute.
                    {
                        Assert.NotNull(activity);
                        Assert.True(methodName.IndexOf(activity.OperationName, StringComparison.Ordinal) >= 0);

                        using (Activity activity1 = aSource.StartActivity(ActivityKind.Client)) // passing default name should trigger CallerMemberName attribute.
                        {
                            Assert.NotNull(activity1);
                            Assert.True(methodName.IndexOf(activity1.OperationName, StringComparison.Ordinal) >= 0);
                            Assert.Equal(ActivityKind.Client, activity1.Kind);
                        }

                        ActivityContext parentContext = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None);
                        List<KeyValuePair<string, object>> tags = new List<KeyValuePair<string, object>>() { new KeyValuePair<string, object>("Key", "Value") };
                        List<ActivityLink> links = new List<ActivityLink>() { new ActivityLink(new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None, "key-value")) };
                        DateTimeOffset startTime = DateTimeOffset.UtcNow;

                        using (Activity activity2 = aSource.StartActivity(ActivityKind.Server, parentContext, tags, links, startTime))
                        {
                            Assert.NotNull(activity2);
                            Assert.True(methodName.IndexOf(activity2.OperationName, StringComparison.Ordinal) >= 0);
                            Assert.Equal(ActivityKind.Server, activity2.Kind);
                            Assert.Equal(tags, activity2.TagObjects);
                            Assert.Equal(links, activity2.Links);
                            Assert.Equal(startTime, activity2.StartTimeUtc);
                            Assert.Equal(parentContext.TraceId, activity2.TraceId);
                            Assert.Equal(parentContext.SpanId, activity2.ParentSpanId);
                            Assert.Equal(parentContext.TraceFlags, activity2.ActivityTraceFlags);
                            Assert.Equal(parentContext.TraceState, activity2.TraceStateString);
                        }
                    }
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestActivitySourceAttachedObject()
        {
            RemoteExecutor.Invoke(() => {
                // All Activities created through the constructor should have same source.
                Assert.True(object.ReferenceEquals(new Activity("a1").Source, new Activity("a2").Source));
                Assert.Equal("", new Activity("a3").Source.Name);
                Assert.Equal(string.Empty, new Activity("a4").Source.Version);

                using ActivitySource aSource = new ActivitySource("SourceToTest", "1.2.3.4");

                // Ensure at least we have a listener to allow Activity creation
                using ActivityListener listener = new ActivityListener();
                listener.ActivityStarted = activity => Assert.NotNull(activity);
                listener.ActivityStopped = activity => Assert.NotNull(activity);
                listener.ShouldListenTo = (activitySource) => object.ReferenceEquals(aSource, activitySource);
                listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.AllData;
                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllData;

                ActivitySource.AddActivityListener(listener);

                using Activity activity = aSource.StartActivity("ActivityToTest");
                Assert.True(object.ReferenceEquals(aSource, activity.Source));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestListeningToConstructedActivityEvents()
        {
            RemoteExecutor.Invoke(() => {
                int activityStartCount = 0;
                int activityStopCount  = 0;

                using (ActivityListener listener = new ActivityListener())
                {
                    listener.ActivityStarted = activity => activityStartCount++;
                    listener.ActivityStopped = activity => activityStopCount++;
                    listener.ShouldListenTo = (activitySource) => activitySource.Name == "" && activitySource.Version == "";
                    listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.AllData;
                    listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllData;

                    ActivitySource.AddActivityListener(listener);

                    Assert.Equal(0, activityStartCount);
                    Assert.Equal(0, activityStopCount);

                    using (Activity a1 = new Activity("a1"))
                    {
                        Assert.Equal(0, activityStartCount);
                        Assert.Equal(0, activityStopCount);

                        a1.Start();

                        Assert.Equal(1, activityStartCount);
                        Assert.Equal(0, activityStopCount);
                    }

                    Assert.Equal(1, activityStartCount);
                    Assert.Equal(1, activityStopCount);
                }

                // Ensure the listener is disposed
                using (Activity a2 = new Activity("a2"))
                {
                    a2.Start();

                    Assert.Equal(1, activityStartCount);
                    Assert.Equal(1, activityStopCount);
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void AllDataAndRecordedSamplingTest()
        {
            RemoteExecutor.Invoke(() => {
                Activity.ForceDefaultIdFormat = true;
                Activity.DefaultIdFormat = ActivityIdFormat.W3C;

                ActivitySource aSource = new ActivitySource("EnsureRecordingTest");

                ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = (activitySource) => true,
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                    {
                        // Access activityOptions.TraceId to ensure generating the non-default value.
                        ActivityTraceId traceId = activityOptions.TraceId;
                        Assert.NotEqual(default(ActivityTraceId), traceId);
                        return ActivitySamplingResult.AllDataAndRecorded;
                    }
                };

                ActivitySource.AddActivityListener(listener);

                // Note: Remote parent is set as NOT recorded
                var parentContext = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None, isRemote: true);

                Activity a = aSource.StartActivity("RecordedActivity", ActivityKind.Internal, parentContext);
                Assert.NotNull(a);

                Assert.True(a.IsAllDataRequested);
                Assert.True(a.Recorded);
                Assert.True((a.Context.TraceFlags & ActivityTraceFlags.Recorded) != 0);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void AllDataSamplingTest()
        {
            RemoteExecutor.Invoke(() => {
                Activity.ForceDefaultIdFormat = true;
                Activity.DefaultIdFormat = ActivityIdFormat.W3C;

                ActivitySource aSource = new ActivitySource("EnsureRecordingTest");

                ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = (activitySource) => true,
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllData
                };

                ActivitySource.AddActivityListener(listener);

                // Note: Remote parent is set as recorded
                var parentContext = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded, isRemote: true);

                Activity a = aSource.StartActivity("RecordedActivity", ActivityKind.Internal, parentContext);
                Assert.NotNull(a);

                Assert.True(a.IsAllDataRequested);
                Assert.False(a.Recorded);
                Assert.False((a.Context.TraceFlags & ActivityTraceFlags.Recorded) != 0);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void PropagationDataSamplingTest()
        {
            RemoteExecutor.Invoke(() => {
                Activity.ForceDefaultIdFormat = true;
                Activity.DefaultIdFormat = ActivityIdFormat.W3C;

                ActivitySource aSource = new ActivitySource("EnsureRecordingTest");

                ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = (activitySource) => true,
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.PropagationData
                };

                ActivitySource.AddActivityListener(listener);

                // Note: Remote parent is set as recorded
                var parentContext = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded, isRemote: true);

                Activity a = aSource.StartActivity("RecordedActivity", ActivityKind.Internal, parentContext);
                Assert.NotNull(a);

                Assert.False(a.IsAllDataRequested);
                Assert.False(a.Recorded);
                Assert.False((a.Context.TraceFlags & ActivityTraceFlags.Recorded) != 0);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void PropagationDataSamplingDoesNotCopyTagsAndLinksTest()
        {
            RemoteExecutor.Invoke(() => {
                Activity.ForceDefaultIdFormat = true;
                Activity.DefaultIdFormat = ActivityIdFormat.W3C;

                using ActivitySource aSource = new ActivitySource("PropagationDataTagsAndLinksTest");

                ActivitySamplingResult result = ActivitySamplingResult.PropagationData;
                int sampledTags = 0;
                int sampledLinks = 0;

                using ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = (activitySource) => ReferenceEquals(activitySource, aSource),
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                    {
                        sampledTags = activityOptions.Tags.Count();
                        sampledLinks = activityOptions.Links.Count();
                        return result;
                    }
                };

                ActivitySource.AddActivityListener(listener);

                KeyValuePair<string, object>[] tags = [new("tag1", "value1"), new("tag2", "value2")];
                ActivityLink[] links = [new ActivityLink(new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None))];

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, default(ActivityContext), tags, links))
                {
                    Assert.NotNull(a);
                    Assert.False(a.IsAllDataRequested);
                    Assert.Empty(a.TagObjects);
                    Assert.Empty(a.Links);
                    Assert.Equal(2, sampledTags);
                    Assert.Equal(1, sampledLinks);
                }

                result = ActivitySamplingResult.AllData;

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, default(ActivityContext), tags, links))
                {
                    Assert.NotNull(a);
                    Assert.True(a.IsAllDataRequested);
                    Assert.Equal(2, a.TagObjects.Count());
                    Assert.Single(a.Links);
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void PropagationDataSamplingWithParentIdDoesNotCopyTagsAndLinksTest()
        {
            RemoteExecutor.Invoke(() => {
                Activity.ForceDefaultIdFormat = true;
                Activity.DefaultIdFormat = ActivityIdFormat.W3C;

                using ActivitySource aSource = new ActivitySource("PropagationDataParentIdTest");

                ActivitySamplingResult result = ActivitySamplingResult.PropagationData;
                int sampledTags = 0;
                int sampledLinks = 0;

                using ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = (activitySource) => ReferenceEquals(activitySource, aSource),
                    SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) =>
                    {
                        sampledTags = activityOptions.Tags.Count();
                        sampledLinks = activityOptions.Links.Count();
                        return result;
                    }
                };

                ActivitySource.AddActivityListener(listener);

                string parentId = "00-0123456789abcdef0123456789abcdef-0123456789abcdef-01";
                KeyValuePair<string, object>[] tags = [new("tag1", "value1")];
                ActivityLink[] links = [new ActivityLink(new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None))];

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, parentId, tags, links))
                {
                    Assert.NotNull(a);
                    Assert.False(a.IsAllDataRequested);
                    Assert.Equal(parentId, a.ParentId);
                    Assert.Empty(a.TagObjects);
                    Assert.Empty(a.Links);
                    Assert.Equal(1, sampledTags);
                    Assert.Equal(1, sampledLinks);
                }

                result = ActivitySamplingResult.AllData;

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, parentId, tags, links))
                {
                    Assert.NotNull(a);
                    Assert.True(a.IsAllDataRequested);
                    Assert.Single(a.TagObjects);
                    Assert.Single(a.Links);
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void PropagationDataSamplingCopiesSamplingTagsButNotCreationTagsTest()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource aSource = new ActivitySource("PropagationDataSamplingTagsTest");

                ActivitySamplingResult result = ActivitySamplingResult.PropagationData;

                using ActivityListener listener = new ActivityListener
                {
                    ShouldListenTo = (activitySource) => ReferenceEquals(activitySource, aSource),
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                    {
                        activityOptions.SamplingTags.Add("sampler.tag", "value");
                        return result;
                    }
                };

                ActivitySource.AddActivityListener(listener);

                KeyValuePair<string, object>[] tags = [new("creation.tag", "value")];

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, default(ActivityContext), tags))
                {
                    Assert.NotNull(a);
                    Assert.False(a.IsAllDataRequested);
                    Assert.Equal([new KeyValuePair<string, object>("sampler.tag", "value")], a.TagObjects);
                }

                result = ActivitySamplingResult.AllData;

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, default(ActivityContext), tags))
                {
                    Assert.NotNull(a);
                    Assert.True(a.IsAllDataRequested);
                    Assert.Contains(a.TagObjects, t => t.Key == "creation.tag" && (string)t.Value == "value");
                    Assert.Contains(a.TagObjects, t => t.Key == "sampler.tag" && (string)t.Value == "value");
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void PropagationDataSamplingWithMultipleListenersCopiesTagsAndLinksIfAnyRequestsDataTest()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource aSource = new ActivitySource("PropagationDataMultipleListenersTest");

                using ActivityListener propagationListener = new ActivityListener
                {
                    ShouldListenTo = (activitySource) => ReferenceEquals(activitySource, aSource),
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.PropagationData
                };

                ActivitySource.AddActivityListener(propagationListener);

                KeyValuePair<string, object>[] tags = [new("tag1", "value1")];
                ActivityLink[] links = [new ActivityLink(new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None))];

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, default(ActivityContext), tags, links))
                {
                    Assert.NotNull(a);
                    Assert.False(a.IsAllDataRequested);
                    Assert.Empty(a.TagObjects);
                    Assert.Empty(a.Links);
                }

                using ActivityListener allDataListener = new ActivityListener
                {
                    ShouldListenTo = (activitySource) => ReferenceEquals(activitySource, aSource),
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllData
                };

                ActivitySource.AddActivityListener(allDataListener);

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, default(ActivityContext), tags, links))
                {
                    Assert.NotNull(a);
                    Assert.True(a.IsAllDataRequested);
                    Assert.Single(a.TagObjects);
                    Assert.Single(a.Links);
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestExpectedListenersReturnValues()
        {
            RemoteExecutor.Invoke(() => {

                int activityStartCount = 0;
                int activityStopCount = 0;

                ActivitySource source = new ActivitySource("MultipleListenerSource");
                ActivityListener [] listeners = new ActivityListener[4];

                listeners[0] = new ActivityListener
                {
                    ActivityStarted = (activity) => { activityStartCount++; Assert.NotNull(activity); },
                    ActivityStopped = (activity) => { activityStopCount++; Assert.NotNull(activity); },
                    ShouldListenTo = (activitySource) => true,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.None,
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.None
                };
                ActivitySource.AddActivityListener(listeners[0]);

                Assert.Null(source.StartActivity("a1"));

                Assert.Equal(0, activityStartCount);
                Assert.Equal(0, activityStopCount);

                listeners[1] = new ActivityListener
                {
                    ActivityStarted = (activity) => { activityStartCount++; Assert.NotNull(activity); },
                    ActivityStopped = (activity) => { activityStopCount++; Assert.NotNull(activity); },
                    ShouldListenTo = (activitySource) => true,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.PropagationData,
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.PropagationData
                };
                ActivitySource.AddActivityListener(listeners[1]);

                using (Activity a2 = source.StartActivity("a2"))
                {
                    Assert.False(a2.IsAllDataRequested);
                    Assert.True((a2.ActivityTraceFlags & ActivityTraceFlags.Recorded) == 0);

                    Assert.Equal(2, activityStartCount);
                    Assert.Equal(0, activityStopCount);
                }

                Assert.Equal(activityStartCount, activityStopCount);
                Assert.Equal(2, activityStopCount);

                listeners[2] = new ActivityListener
                {
                    ActivityStarted = (activity) => { activityStartCount++; Assert.NotNull(activity); },
                    ActivityStopped = (activity) => { activityStopCount++; Assert.NotNull(activity); },
                    ShouldListenTo = (activitySource) => true,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.AllData,
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllData
                };
                ActivitySource.AddActivityListener(listeners[2]);

                using (Activity a3 = source.StartActivity("a3"))
                {
                    Assert.True(a3.IsAllDataRequested);
                    Assert.True((a3.ActivityTraceFlags & ActivityTraceFlags.Recorded) == 0);

                    Assert.Equal(5, activityStartCount);
                    Assert.Equal(2, activityStopCount);
                }

                Assert.Equal(activityStartCount, activityStopCount);
                Assert.Equal(5, activityStopCount);

                listeners[3] = new ActivityListener
                {
                    ActivityStarted = (activity) => { activityStartCount++; Assert.NotNull(activity); },
                    ActivityStopped = (activity) => { activityStopCount++; Assert.NotNull(activity); },
                    ShouldListenTo = (activitySource) => true,
                    SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.AllDataAndRecorded,
                    Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllDataAndRecorded
                };
                ActivitySource.AddActivityListener(listeners[3]);

                using (Activity a4 = source.StartActivity("a4"))
                {
                    Assert.True(a4.IsAllDataRequested);
                    Assert.True((a4.ActivityTraceFlags & ActivityTraceFlags.Recorded) != 0, $"a4.ActivityTraceFlags failed: {a4.ActivityTraceFlags}");

                    Assert.Equal(9, activityStartCount);
                    Assert.Equal(5, activityStopCount);
                }

                foreach (IDisposable listener in listeners)
                {
                    listener.Dispose();
                }

                Assert.Equal(activityStartCount, activityStopCount);
                Assert.Equal(9, activityStopCount);
                Assert.Null(source.StartActivity("a5"));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestActivityCreationProperties()
        {
            RemoteExecutor.Invoke(() => {
                ActivitySource source = new ActivitySource("MultipleListenerSource");

                using ActivityListener listener = new ActivityListener();
                listener.ActivityStarted = activity => Assert.NotNull(activity);
                listener.ActivityStopped = activity => Assert.NotNull(activity);
                listener.ShouldListenTo = (activitySource) => true;
                listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.AllData;
                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllData;

                ActivitySource.AddActivityListener(listener);

                ActivityContext ctx = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded, "key0-value0");

                List<ActivityLink> links = new List<ActivityLink>();
                links.Add(new ActivityLink(new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None, "key1-value1")));
                links.Add(new ActivityLink(new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None, "key2-value2")));

                List<KeyValuePair<string, object>> attributes = new List<KeyValuePair<string, object>>();
                attributes.Add(new KeyValuePair<string, object>("tag1", "tagValue1"));
                attributes.Add(new KeyValuePair<string, object>("tag2", "tagValue2"));
                attributes.Add(new KeyValuePair<string, object>("tag3", "tagValue3"));

                DateTimeOffset startTime = DateTimeOffset.UtcNow;

                using (Activity activity = source.StartActivity("a1", ActivityKind.Client, ctx, attributes, links, startTime))
                {
                    Assert.NotNull(activity);
                    Assert.Equal("a1", activity.OperationName);
                    Assert.Equal("a1", activity.DisplayName);
                    Assert.Equal(ActivityKind.Client, activity.Kind);
                    Assert.Equal(startTime, activity.StartTimeUtc);

                    Assert.Equal(ctx.TraceId, activity.TraceId);
                    Assert.Equal(ctx.SpanId, activity.ParentSpanId);
                    Assert.NotEqual(ctx.TraceFlags, activity.ActivityTraceFlags);
                    Assert.True(ctx.TraceFlags.HasFlag(ActivityTraceFlags.Recorded));
                    Assert.False(activity.ActivityTraceFlags.HasFlag(ActivityTraceFlags.Recorded));
                    Assert.False(activity.Recorded);
                    Assert.Equal(ctx.TraceState, activity.TraceStateString);
                    Assert.Equal(ActivityIdFormat.W3C, activity.IdFormat);

                    foreach (KeyValuePair<string, object> pair in attributes)
                    {
                        Assert.NotEqual(default, activity.Tags.FirstOrDefault((p) => pair.Key == p.Key && pair.Value == pair.Value));
                    }

                    foreach (ActivityLink link in links)
                    {
                        Assert.NotEqual(default, activity.Links.FirstOrDefault((l) => link == l));
                    }
                }

                using Activity activity1 = source.StartActivity("a2", ActivityKind.Client, "NoW3CParentId", attributes, links);
                Assert.Equal(ActivityIdFormat.Hierarchical, activity1.IdFormat);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestDefaultParentContext()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource aSource = new ActivitySource("ParentContext");
                using ActivityListener listener = new ActivityListener();

                listener.ShouldListenTo = (activitySource) => activitySource.Name == "ParentContext";
                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    Activity c = Activity.Current;
                    if (c != null)
                    {
                        Assert.Equal(c.Context, activityOptions.Parent);
                    }

                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener);
                using Activity a = aSource.StartActivity("a", ActivityKind.Server, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), 0));
                using Activity b = aSource.StartActivity("b");
                Assert.Equal(a.Context, b.Parent.Context);
            }).Dispose();
        }

        [Fact]
        public void TestActivityContextParsing()
        {
            const string w3cId = "00-99d43cb30a4cdb4fbeee3a19c29201b0-e82825765f051b47-01";
            Assert.True(ActivityContext.TryParse(w3cId, "k=v", out ActivityContext context));
            Assert.Equal("99d43cb30a4cdb4fbeee3a19c29201b0", context.TraceId.ToHexString());
            Assert.Equal("e82825765f051b47", context.SpanId.ToHexString());
            Assert.Equal(ActivityTraceFlags.Recorded, context.TraceFlags);
            Assert.Equal("k=v", context.TraceState);
            Assert.False(context.IsRemote);

            Assert.True(ActivityContext.TryParse(w3cId, "k=v", isRemote: true, out context));
            Assert.Equal("99d43cb30a4cdb4fbeee3a19c29201b0", context.TraceId.ToHexString());
            Assert.Equal("e82825765f051b47", context.SpanId.ToHexString());
            Assert.Equal(ActivityTraceFlags.Recorded, context.TraceFlags);
            Assert.Equal("k=v", context.TraceState);
            Assert.True(context.IsRemote);

            Assert.True(ActivityContext.TryParse(w3cId, "k=v", isRemote: false, out context));
            Assert.Equal("99d43cb30a4cdb4fbeee3a19c29201b0", context.TraceId.ToHexString());
            Assert.Equal("e82825765f051b47", context.SpanId.ToHexString());
            Assert.Equal(ActivityTraceFlags.Recorded, context.TraceFlags);
            Assert.Equal("k=v", context.TraceState);
            Assert.False(context.IsRemote);

            context = ActivityContext.Parse(w3cId, "k=v");
            Assert.Equal("99d43cb30a4cdb4fbeee3a19c29201b0", context.TraceId.ToHexString());
            Assert.Equal("e82825765f051b47", context.SpanId.ToHexString());
            Assert.Equal(ActivityTraceFlags.Recorded, context.TraceFlags);
            Assert.Equal("k=v", context.TraceState);
            Assert.False(context.IsRemote);

            context = ActivityContext.Parse(w3cId, null);
            Assert.Null(context.TraceState);
            Assert.False(context.IsRemote);

            Assert.False(ActivityContext.TryParse(null, "k=v", out context));
            Assert.Throws<ArgumentNullException>(() => ActivityContext.Parse(null, null));
            Assert.Throws<ArgumentException>(() => ActivityContext.Parse("BadW3C", null));

            const string invalidW3CContext = "00-Z9d43cb30a4cdb4fbeee3a19c29201b0-e82825765f051b47-01";
            Assert.False(ActivityContext.TryParse(invalidW3CContext, null, out context));
            Assert.False(ActivityContext.TryParse(invalidW3CContext, null, isRemote: true, out context));
            Assert.False(ActivityContext.TryParse(invalidW3CContext, null, isRemote: false, out context));
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestCreatingActivityUsingDifferentParentIds()
        {
            RemoteExecutor.Invoke(() => {

                const string w3cId = "00-99d43cb30a4cdb4fbeee3a19c29201b0-e82825765f051b47-01";
                const string hierarchicalId = "SomeId";

                int callingByContext = 0;
                int callingByParentId = 0;

                using ActivitySource aSource = new ActivitySource("ParentIdsTest");
                using ActivityListener listener1 = new ActivityListener();  // will have context callback only
                using ActivityListener listener2 = new ActivityListener();  // will have parent id  callback only
                using ActivityListener listener3 = new ActivityListener();  // will have both context and parent Id callbacks

                listener1.ShouldListenTo = listener2.ShouldListenTo = listener3.ShouldListenTo = (activitySource) => activitySource.Name == "ParentIdsTest";
                listener1.Sample = listener3.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    callingByContext++;

                    Assert.Equal(new ActivityContext(ActivityTraceId.CreateFromString(w3cId.AsSpan(3,  32)), ActivitySpanId.CreateFromString(w3cId.AsSpan(36, 16)), ActivityTraceFlags.Recorded),
                                 activityOptions.Parent);

                    return ActivitySamplingResult.AllData;
                };
                listener2.SampleUsingParentId = listener3.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) =>
                {
                    callingByParentId++;
                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener1);
                ActivitySource.AddActivityListener(listener2);
                ActivitySource.AddActivityListener(listener3);


                // Create Activity using hierarchical Id, should trigger calling listener 2 and listener 3 only.
                using Activity a = aSource.StartActivity("a", ActivityKind.Client, hierarchicalId);
                Assert.Equal(2, callingByParentId);
                Assert.Equal(0, callingByContext);

                // Create Activity using W3C Id, should trigger calling all listeners.
                using Activity b = aSource.StartActivity("b", ActivityKind.Client, w3cId);
                Assert.Equal(4, callingByParentId);
                Assert.Equal(1, callingByContext);

                ActivityTraceId traceId = ActivityTraceId.CreateFromString("99d43cb30a4cdb4fbeee3a19c29201b0".AsSpan());

                Assert.NotEqual("99d43cb30a4cdb4fbeee3a19c29201b0", a.TraceId.ToHexString());
                Assert.Equal("99d43cb30a4cdb4fbeee3a19c29201b0", b.TraceId.ToHexString());
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestActivityContextIsRemote()
        {
            RemoteExecutor.Invoke(() => {
                ActivityContext ctx = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), default);
                Assert.False(ctx.IsRemote);

                bool isRemote = false;

                using ActivitySource aSource = new ActivitySource("RemoteContext");
                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => activitySource.Name == "RemoteContext";

                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    isRemote = activityOptions.Parent.IsRemote;
                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener);

                foreach (bool b in new bool[] { true, false })
                {
                    ctx = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), default, default, b);
                    Assert.Equal(b, ctx.IsRemote);

                    aSource.StartActivity("a1", default, ctx);
                    Assert.Equal(b , isRemote);
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestTraceIdAutoGeneration()
        {
            RemoteExecutor.Invoke(() => {

                using ActivitySource aSource = new ActivitySource("TraceIdAutoGeneration");
                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => activitySource.Name == "TraceIdAutoGeneration";

                ActivityContext ctx = default;

                bool forceGenerateTraceId = false;

                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    ctx = forceGenerateTraceId ? new ActivityContext(activityOptions.TraceId, default, default) : activityOptions.Parent;
                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener);

                using (aSource.StartActivity("a1", default, ctx))
                {
                    Assert.Equal(default, ctx);
                }

                forceGenerateTraceId = true;

                Activity activity = aSource.StartActivity("a2", default, ctx);

                Assert.NotNull(activity);

                if (activity.IdFormat == ActivityIdFormat.W3C)
                {
                    Assert.NotEqual(default, ctx);
                    Assert.Equal(ctx.TraceId, activity.TraceId);
                    Assert.Equal(ctx.SpanId.ToHexString(), activity.ParentSpanId.ToHexString());
                    Assert.Equal(default(ActivitySpanId).ToHexString(), ctx.SpanId.ToHexString());
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestTraceIdAutoGenerationWithNullParentId()
        {
            RemoteExecutor.Invoke(() => {

                using ActivitySource aSource = new ActivitySource("TraceIdAutoGenerationWithNullParent");
                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => activitySource.Name == "TraceIdAutoGenerationWithNullParent";

                ActivityContext ctx = default;

                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    ctx = new ActivityContext(activityOptions.TraceId, default, default);
                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener);

                Activity activity = aSource.StartActivity("a2", default, null);

                Assert.NotNull(activity);

                if (activity.IdFormat == ActivityIdFormat.W3C)
                {
                    Assert.NotEqual(default, ctx);
                    Assert.Equal(ctx.TraceId, activity.TraceId);
                    Assert.Equal(ctx.SpanId, activity.ParentSpanId);
                    Assert.Equal(default(ActivitySpanId), activity.ParentSpanId);
                    Assert.Equal(default(ActivitySpanId), ctx.SpanId);
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestEventNotificationOrder()
        {
            RemoteExecutor.Invoke(() => {

                Activity parent = Activity.Current;
                Activity child = null;

                using ActivitySource aSource = new ActivitySource("EventNotificationOrder");
                using ActivityListener listener = new ActivityListener();

                listener.ShouldListenTo = (activitySource) => activitySource.Name == "EventNotificationOrder";
                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllData;
                listener.ActivityStopped = a => Assert.Equal(child, Activity.Current);

                ActivitySource.AddActivityListener(listener);

                using (child = aSource.StartActivity("a1"))
                {
                    Assert.NotNull(child);
                    // by the end of this block, the stop event notification will fire and ActivityListener.ActivityStopped will get called.
                    // assert there that the created activity is still set as Current activity.
                }

                // Now the Current should be restored back.
                Assert.Equal(parent, Activity.Current);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestAddingSamplerTags()
        {
            RemoteExecutor.Invoke(() => {

                using ActivitySource aSource = new ActivitySource("SamplerTags1");
                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => activitySource.Name == "SamplerTags1";

                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    activityOptions.SamplingTags.Add("tag1", "value1");
                    activityOptions.SamplingTags.Add("tag2", "value2");
                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener);

                using Activity activity = aSource.StartActivity("a1");

                Assert.NotNull(activity);
                Assert.Equal(2, activity.TagObjects.Count());
                Assert.Equal(new KeyValuePair<string, object>("tag1", "value1"), activity.TagObjects.ElementAt(0));
                Assert.Equal(new KeyValuePair<string, object>("tag2", "value2"), activity.TagObjects.ElementAt(1));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestAddingSamplerTagsUsingParentId()
        {
            RemoteExecutor.Invoke(() => {

                using ActivitySource aSource = new ActivitySource("SamplerTags2");
                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => activitySource.Name == "SamplerTags2";

                listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) =>
                {
                    activityOptions.SamplingTags.Add("tag1", "value1");
                    activityOptions.SamplingTags.Add("tag2", "value2");
                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener);

                Activity activity = aSource.StartActivity("a1", ActivityKind.Client, "SomeParent");

                Assert.NotNull(activity);
                Assert.Equal(2, activity.TagObjects.Count());
                Assert.Equal(new KeyValuePair<string, object>("tag1", "value1"), activity.TagObjects.ElementAt(0));
                Assert.Equal(new KeyValuePair<string, object>("tag2", "value2"), activity.TagObjects.ElementAt(1));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestNotAddedSamplerTags()
        {
            RemoteExecutor.Invoke(() => {

                using ActivitySource aSource = new ActivitySource("SamplerTags3");
                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => activitySource.Name == "SamplerTags3";

                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    activityOptions.SamplingTags.Add("tag1", "value1");
                    Assert.Fail("This callback shouldn't be called at all.");
                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener);

                // activity should be null as no listener asked for creation.
                using Activity activity = aSource.StartActivity("a1", ActivityKind.Client, "NonW3CParentId");

                Assert.Null(activity);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestDefaultTraceIdWithHierarchicalParentId()
        {
            RemoteExecutor.Invoke(() => {

                using ActivitySource aSource = new ActivitySource("SamplerTags4");
                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => activitySource.Name == "SamplerTags4";

                listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) =>
                {
                    Assert.Equal(default, activityOptions.TraceId);
                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener);

                Activity activity = aSource.StartActivity("a1", ActivityKind.Client, "HierarchicalParentId");

                Assert.NotNull(activity);
                // activity has no parent. expected default trace Id.
                Assert.Equal(default, activity.TraceId);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestAddingSamplerTagsFromMultipleListeners()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource aSource = new ActivitySource("SamplerTags5");
                using ActivityListener listener1 = new ActivityListener();
                using ActivityListener listener2 = new ActivityListener();
                listener1.ShouldListenTo = (activitySource) => activitySource.Name == "SamplerTags5";
                listener2.ShouldListenTo = (activitySource) => activitySource.Name == "SamplerTags5";

                listener1.Sample = listener2.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    if (activityOptions.SamplingTags.Count == 0)
                        activityOptions.SamplingTags.Add("tag1", "value1");
                    else
                        activityOptions.SamplingTags.Add("tag2", "value2");

                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener1);
                ActivitySource.AddActivityListener(listener2);

                using Activity activity = aSource.StartActivity("a1");

                Assert.NotNull(activity);
                Assert.Equal(2, activity.TagObjects.Count());
                Assert.Equal(new KeyValuePair<string, object>("tag1", "value1"), activity.TagObjects.ElementAt(0));
                Assert.Equal(new KeyValuePair<string, object>("tag2", "value2"), activity.TagObjects.ElementAt(1));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestSamplerTagsWithMixedListenerModels()
        {
            RemoteExecutor.Invoke(() => {
                const string w3cId = "00-99d43cb30a4cdb4fbeee3a19c29201b0-e82825765f051b47-01";

                using ActivitySource aSource = new ActivitySource("SamplerTags6");
                using ActivityListener listener1 = new ActivityListener();
                using ActivityListener listener2 = new ActivityListener();
                listener1.ShouldListenTo = (activitySource) => activitySource.Name == "SamplerTags6";
                listener2.ShouldListenTo = (activitySource) => activitySource.Name == "SamplerTags6";

                // listener1 provide SampleUsingParentId callback and doesn't provide Sample
                listener1.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) =>
                {
                    activityOptions.SamplingTags.Add("tag1", "value1");
                    return ActivitySamplingResult.AllData;
                };

                // listener2 provide Sample callback and doesn't provide SampleUsingParentId
                // Sample should get called as we convert the w3c id to a context.
                listener2.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    activityOptions.SamplingTags.Add("tag2", "value2");
                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener1);
                ActivitySource.AddActivityListener(listener2);

                using Activity activity = aSource.StartActivity("a1", ActivityKind.Client, w3cId);

                Assert.NotNull(activity);
                Assert.Equal(2, activity.TagObjects.Count());
                Assert.Equal(new KeyValuePair<string, object>("tag1", "value1"), activity.TagObjects.ElementAt(0));
                Assert.Equal(new KeyValuePair<string, object>("tag2", "value2"), activity.TagObjects.ElementAt(1));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestHasRemoteParent()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource aSource = new ActivitySource("HasRemoteParent");
                using ActivityListener listener1 = new ActivityListener();
                listener1.ShouldListenTo = (activitySource) => activitySource == aSource;

                listener1.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.AllData;
                listener1.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllData;

                ActivitySource.AddActivityListener(listener1);

                using (Activity activity = aSource.StartActivity("a1", ActivityKind.Client))
                {
                    Assert.False(activity.HasRemoteParent);
                }

                using (Activity activity = aSource.StartActivity("a2", ActivityKind.Client, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), 0, null, false)))
                {
                    Assert.False(activity.HasRemoteParent);
                }

                using (Activity activity = aSource.StartActivity("a3", ActivityKind.Client, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), 0, null, true)))
                {
                    Assert.True(activity.HasRemoteParent);
                }

                using (Activity activity = aSource.CreateActivity("a2", ActivityKind.Client, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), 0, null, false)))
                {
                    Assert.False(activity.HasRemoteParent);
                    activity.Start();
                    Assert.False(activity.HasRemoteParent);
                }

                using (Activity activity = aSource.CreateActivity("a3", ActivityKind.Client, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), 0, null, true)))
                {
                    Assert.True(activity.HasRemoteParent);
                    activity.Start();
                    Assert.True(activity.HasRemoteParent);
                }

                using (Activity activity = new Activity("a4"))
                {
                    Assert.False(activity.HasRemoteParent);
                    activity.Start();
                    Assert.False(activity.HasRemoteParent);
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestAddSamplerAndActivityCreationTags()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource aSource = new ActivitySource("SamplerTags7");
                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => activitySource.Name == "SamplerTags7";

                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    activityOptions.SamplingTags.Add("SamplerTag1", "SamplerValue1");
                    return ActivitySamplingResult.AllData;
                };

                ActivitySource.AddActivityListener(listener);

                ActivityTagsCollection tags = new ActivityTagsCollection();
                tags["tag1"] = "value1";
                tags["tag2"] = "value2";

                using Activity activity = aSource.StartActivity("a1", ActivityKind.Client, default(ActivityContext), tags);

                Assert.NotNull(activity);
                Assert.Equal(3, activity.TagObjects.Count());
                Assert.Equal(new KeyValuePair<string, object>("tag1", "value1"), activity.TagObjects.ElementAt(0));
                Assert.Equal(new KeyValuePair<string, object>("tag2", "value2"), activity.TagObjects.ElementAt(1));
                Assert.Equal(new KeyValuePair<string, object>("SamplerTag1", "SamplerValue1"), activity.TagObjects.ElementAt(2));
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void RestoreOriginalParentTest()
        {
            RemoteExecutor.Invoke(() =>
            {
                using ActivitySource source = new ActivitySource("OriginalParentSource");
                using ActivityListener listener = new ActivityListener();

                listener.ShouldListenTo = (activitySource) => object.ReferenceEquals(source, activitySource);
                listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.AllData;
                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllData;
                ActivitySource.AddActivityListener(listener);

                Assert.Null(Activity.Current);

                using (Activity c = source.StartActivity("Root"))
                {
                    Assert.NotNull(Activity.Current);
                    Assert.Equal("Root", Activity.Current.OperationName);

                    // Create Activity with the parent context to not use Activity.Current as a parent
                    using (Activity d = source.StartActivity("Child", default, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), default, default)))
                    {
                        Assert.NotNull(Activity.Current);
                        Assert.Equal("Child", Activity.Current.OperationName);
                    }

                    // Now the child activity stopped. We used to restore null to the Activity.Current but now we restore
                    // the original parent stored in Activity.Current before we started the Activity.
                    Assert.NotNull(Activity.Current);
                    Assert.Equal("Root", Activity.Current.OperationName);
                }
                Assert.Null(Activity.Current);
            }).Dispose();
        }


        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestActivityCreate()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource aSource = new ActivitySource("SourceActivityCreatorListener");
                int counter = 0;
                Assert.False(aSource.HasListeners());

                // No Listeners. return nulls

                Activity a1 = aSource.CreateActivity("a1", default);
                Assert.Null(a1);
                a1 = aSource.CreateActivity("a1", default, "StringParentId");
                Assert.Null(a1);
                a1 = aSource.CreateActivity("a1", default, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), default, default));
                Assert.Null(a1);

                // Enable Listener

                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => object.ReferenceEquals(aSource, activitySource);
                listener.ActivityStarted = activity => counter++;
                listener.ActivityStopped = activity => counter--;
                listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.AllDataAndRecorded;
                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllDataAndRecorded;
                ActivitySource.AddActivityListener(listener);
                Assert.True(aSource.HasListeners());

                Activity root = Activity.Current;

                using (Activity a2 = aSource.CreateActivity("a2", ActivityKind.Server))
                {
                    Assert.NotNull(a2);
                    Assert.Equal(root, Activity.Current);
                    Assert.Equal(ActivityKind.Server, a2.Kind);
                    Assert.Equal(0, counter);
                    a2.Start();
                    Assert.Equal(1, counter);
                    Assert.Equal(a2, Activity.Current);
                    Assert.Equal(root, a2.Parent);

                    List<KeyValuePair<string, object>> tags = new List<KeyValuePair<string, object>>() { new KeyValuePair<string, object>("Key", "Value") };
                    List<ActivityLink> links = new List<ActivityLink>() { new ActivityLink(new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None, "key-value")) };
                    using (Activity a3 = aSource.CreateActivity("a3", ActivityKind.Client, "ParentId", tags, links))
                    {
                        Assert.NotNull(a3);
                        Assert.Equal(tags, a3.TagObjects);
                        Assert.Equal(links, a3.Links);
                        Assert.Equal(ActivityKind.Client, a3.Kind);
                        Assert.Equal(a2, Activity.Current);
                        Assert.Equal(1, counter);
                        a3.Start();
                        Assert.Equal(2, counter);
                        Assert.Equal(a3, Activity.Current);
                        Assert.Null(a3.Parent);
                        Assert.Equal("ParentId", a3.ParentId);

                        ActivityContext parentContext = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);
                        using (Activity a4 = aSource.CreateActivity("a4", ActivityKind.Internal, parentContext, tags, links))
                        {
                            Assert.NotNull(a4);
                            Assert.Equal(tags, a4.TagObjects);
                            Assert.Equal(links, a4.Links);
                            Assert.Equal(ActivityKind.Internal, a4.Kind);
                            Assert.Equal(a3, Activity.Current);
                            Assert.Equal(2, counter);
                            a4.Start();
                            Assert.Equal(3, counter);
                            Assert.Equal(a4, Activity.Current);
                            Assert.Null(a4.Parent);
                            Assert.Equal(parentContext.TraceId, a4.TraceId);
                            Assert.Equal(parentContext.SpanId, a4.ParentSpanId);
                            Assert.Equal(parentContext.TraceFlags, a4.ActivityTraceFlags);
                            Assert.Equal(parentContext.TraceState, a4.TraceStateString);
                        }

                        Assert.Equal(2, counter);
                        Assert.Equal(a3, Activity.Current);
                    }

                    Assert.Equal(1, counter);
                    Assert.Equal(a2, Activity.Current);
                }

                Assert.Equal(0, counter);
                Assert.Equal(root, Activity.Current);

            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestAddingMorePropertiesWithActivityCreate()
        {
            RemoteExecutor.Invoke(() => {
                using ActivitySource aSource = new ActivitySource("SourceActivityCreator");

                List<KeyValuePair<string, object>> tagsToCheckAgainst = null;
                List<KeyValuePair<string, string>> baggageToCheckAgainst = null;
                List<ActivityLink> linksToCheckAgainst = null;

                Activity.Current = null;

                // Enable Listener

                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => object.ReferenceEquals(aSource, activitySource);
                listener.ActivityStarted = activity =>
                {
                    Assert.Equal(tagsToCheckAgainst, activity.TagObjects);
                    Assert.Equal(linksToCheckAgainst, activity.Links);
                    Assert.Equal(baggageToCheckAgainst, activity.Baggage);
                };
                listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) => ActivitySamplingResult.AllDataAndRecorded;
                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) => ActivitySamplingResult.AllDataAndRecorded;
                ActivitySource.AddActivityListener(listener);

                ActivityContext ac = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None, "key-value");
                linksToCheckAgainst = new List<ActivityLink>() {new ActivityLink(ac)};

                using (Activity a = aSource.CreateActivity("a", ActivityKind.Server, default(string), default, linksToCheckAgainst))
                {
                    Assert.NotNull(a);
                    a.AddTag("tag1", "value1");
                    a.AddBaggage("baggage1", "value1");

                    tagsToCheckAgainst = new List<KeyValuePair<string, object>>() { new KeyValuePair<string, object>("tag1", "value1")};
                    baggageToCheckAgainst = new List<KeyValuePair<string, string>>() { new KeyValuePair<string, string>("baggage1", "value1")};

                    a.Start();
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestTraceState()
        {
            RemoteExecutor.Invoke(() => {

                using ActivitySource aSource = new ActivitySource("SourceActivityTraceStateTest");
                Activity.Current = null;

                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => object.ReferenceEquals(aSource, activitySource);
                ActivitySource.AddActivityListener(listener);

                bool setTraceWithStringParent = false;
                string? traceStateValueWithStringParent = null;
                string? floatingTraceState = null;

                SampleActivity<string> sampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) =>
                {
                    if (setTraceWithStringParent)
                    {
                        activityOptions = activityOptions with { TraceState = traceStateValueWithStringParent };
                    }
                    return ActivitySamplingResult.AllDataAndRecorded;
                };
                listener.SampleUsingParentId = sampleUsingParentId;

                bool setTraceWithContextParent = false;
                string? traceStateValueWithContextParent = null;

                SampleActivity<ActivityContext> sampleUsingContext = (ref ActivityCreationOptions<ActivityContext> activityOptions) => {
                    if (floatingTraceState is not null)
                    {
                        Assert.Equal(floatingTraceState, activityOptions.TraceState);
                    }
                    if (setTraceWithContextParent)
                    {
                        activityOptions = activityOptions with { TraceState = traceStateValueWithContextParent };
                    }
                    return ActivitySamplingResult.AllDataAndRecorded;
                };

                listener.Sample = sampleUsingContext;

                //
                // Test not setting trace state when creating Activity with parent name
                //

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, "SomeParent"))
                {
                    Assert.Null(a.TraceStateString);
                }

                //
                // Test setting trace state when creating Activity with parent name
                //

                setTraceWithStringParent = true;
                traceStateValueWithStringParent = "state1";

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, "SomeParent"))
                {
                    Assert.Equal(traceStateValueWithStringParent, a.TraceStateString);
                }

                //
                // Test not setting trace state when creating Activity with Context
                //

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None)))
                {
                    Assert.Null(a.TraceStateString);
                }

                //
                // Test not setting trace state when creating Activity with Context. Pick the trace state from the context
                //

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None, "state0")))
                {
                    Assert.Equal("state0", a.TraceStateString);
                }

                //
                // Test setting trace state when creating Activity with context
                //

                setTraceWithContextParent = true;
                traceStateValueWithContextParent = "state2";

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None, "state0")))
                {
                    Assert.Equal(traceStateValueWithContextParent, a.TraceStateString);
                }

                //
                // Test setting trace state when creating Activity with W3C parent
                //

                listener.SampleUsingParentId = null;
                traceStateValueWithContextParent = "state3";
                using (Activity a = aSource.CreateActivity("a", ActivityKind.Server, "00-99d43cb30a4cdb4fbeee3a19c29201b0-e82825765f051b47-01", default, default, ActivityIdFormat.W3C))
                {
                    Assert.Equal(traceStateValueWithContextParent, a.TraceStateString);
                }

                //
                // Test setting trace state when having 2 listeners, one have the parent Id callback and the second has the context callback
                //

                using ActivityListener listener1 = new ActivityListener();
                listener1.ShouldListenTo = (activitySource) => object.ReferenceEquals(aSource, activitySource);
                listener1.SampleUsingParentId = sampleUsingParentId;
                ActivitySource.AddActivityListener(listener1);

                traceStateValueWithStringParent  = "state4";
                traceStateValueWithContextParent = "state5";

                using (Activity a = aSource.CreateActivity("a", ActivityKind.Server, "00-99d43cb30a4cdb4fbeee3a19c29201b0-e82825765f051b47-01", default, default, ActivityIdFormat.W3C))
                {
                    Assert.Equal(traceStateValueWithStringParent, a.TraceStateString); // listener1 is the last one overwrite the trace state, should win.
                }

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None, "state0")))
                {
                    Assert.Equal(traceStateValueWithContextParent, a.TraceStateString); // listener is the only one registered to handle context, should win.
                }

                // Now flip the order of the listener callbacks

                listener.Sample = null;
                listener.SampleUsingParentId = sampleUsingParentId;
                listener1.SampleUsingParentId = null;
                listener1.Sample = sampleUsingContext;

                using (Activity a = aSource.CreateActivity("a", ActivityKind.Server, "00-99d43cb30a4cdb4fbeee3a19c29201b0-e82825765f051b47-01", default, default, ActivityIdFormat.W3C))
                {
                    Assert.Equal(traceStateValueWithContextParent, a.TraceStateString); // listener1 is the last one overwrite the trace state, should win.
                }

                using (Activity a = aSource.StartActivity("a", ActivityKind.Server, new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.None, "state0")))
                {
                    Assert.Equal(traceStateValueWithContextParent, a.TraceStateString); // listener1 is the only one registered to handle context, should win.
                }

                //
                // Test setting the trace state in one listener will be accessible in the next listener
                //

                floatingTraceState = traceStateValueWithStringParent;
                using (Activity a = aSource.CreateActivity("a", ActivityKind.Server, "00-99d43cb30a4cdb4fbeee3a19c29201b0-e82825765f051b47-01", default, default, ActivityIdFormat.W3C))
                {
                    Assert.Equal(traceStateValueWithContextParent, a.TraceStateString); // listener1 is the last one overwrite the trace state, should win.
                }

            }).Dispose();
        }

        // --------------------------------------------------------------------------------------------------------------------------------------------------------------------------
        // Here is the sequence for how we determin the IdFormat of the Activity we create using ActivitySource:
        // --------------------------------------------------------------------------------------------------------------------------------------------------------------------------
        //  - Use the IdFormat passed to the ActivitySource.Create if it is not "Unknown". Otherwise, goto next step.
        //  - If Activity.ForceDefaultIdFormat is true, then use the value Activity.DefaultIdFormat.  Otherwise, goto next step.
        //  - If the parentId string is null and parent ActivityContext is default and we have Activity.Current != null, then use Activity.Current.IdFormat. Otherwise, goto next step.
        //  - If the parentId string is null and parent ActivityContext is default and we have Activity.Current == null, then use Activity.DefaultIdFormat. Otherwise, goto next step.
        //  - If we have non default parent ActivityContext, then use W3C. Otherwise, goto next step.
        //  - if we have non null parent id string, try to parse it to W3C. If parsing succeeded then use W3C format. otherwise use Hierarchical format.
        // --------------------------------------------------------------------------------------------------------------------------------------------------------------------------

        //           --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------
        //           Activity.DefaultIdFormat, Activity.Create(idFormat),   Activity.Current.IdFormat,      parent id,  default parent context, validate trace Id,  expected create format, expected start format
        //           --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------
        [InlineData($"Unknown,                  Unknown,                    Unknown,                        null,       true,                   false,              Default,                Default")]
        [InlineData($"Unknown,                  Unknown,                    W3C,                            null,       true,                   false,              W3C,                    W3C")]
        [InlineData($"Unknown,                  Unknown,                    Hierarchical,                   null,       true,                   false,              Hierarchical,           Hierarchical")]

        [InlineData($"Unknown,                  Unknown,                    Unknown,                        NonWC3,     true,                   false,              Hierarchical,           Hierarchical")]
        [InlineData($"Unknown,                  Unknown,                    Unknown,                        W3C,        true,                   false,              W3C,                    W3C")]
        [InlineData($"Unknown,                  Unknown,                    Unknown,                        null,       false,                  false,              W3C,                    W3C")]

        [InlineData($"W3C,                      Unknown,                    Unknown,                        null,       true,                   false,              W3C,                    W3C")]
        [InlineData($"Hierarchical,             Unknown,                    Unknown,                        null,       true,                   false,              Hierarchical,           Hierarchical")]
        [InlineData($"W3C,                      Unknown,                    Hierarchical,                   null,       true,                   false,              W3C,                    W3C")]
        [InlineData($"Hierarchical,             Unknown,                    W3C,                            null,       true,                   false,              Hierarchical,           Hierarchical")]
        [InlineData($"W3C,                      Unknown,                    Unknown,                        NonW3C,     true,                   false,              W3C,                    W3C")]
        [InlineData($"Hierarchical,             Unknown,                    Unknown,                        W3C,        true,                   false,              Hierarchical,           Hierarchical")]
        [InlineData($"W3C,                      Unknown,                    Unknown,                        null,       false,                  false,              W3C,                    W3C")]
        [InlineData($"Hierarchical,             Unknown,                    Unknown,                        null,       false,                  false,              Hierarchical,           Hierarchical")]

        [InlineData($"Unknown,                  W3C,                        Unknown,                        null,       true,                   false,              W3C,                    Default")]
        [InlineData($"Hierarchical,             W3C,                        Unknown,                        null,       true,                   false,              W3C,                    Hierarchical")]
        [InlineData($"Unknown,                  W3C,                        Hierarchical,                   null,       true,                   false,              W3C,                    Hierarchical")]
        [InlineData($"Hierarchical,             W3C,                        Hierarchical,                   null,       true,                   false,              W3C,                    Hierarchical")]
        [InlineData($"Hierarchical,             W3C,                        Hierarchical,                   NonW3C,     true,                   false,              W3C,                    Hierarchical")]

        [InlineData($"Unknown,                  Hierarchical,               Unknown,                        null,       true,                   false,              Hierarchical,           Default")]
        [InlineData($"W3C,                      Hierarchical,               Unknown,                        null,       true,                   false,              Hierarchical,           W3C")]
        [InlineData($"Unknown,                  Hierarchical,               W3C,                            null,       true,                   false,              Hierarchical,           W3C")]
        [InlineData($"W3C,                      Hierarchical,               Hierarchical,                   null,       true,                   false,              Hierarchical,           W3C")]
        [InlineData($"W3C,                      Hierarchical,               Hierarchical,                   W3C,        true,                   false,              Hierarchical,           W3C")]
        [InlineData($"Unknown,                  Hierarchical,               Unknown,                        null,       false,                  false,              Hierarchical,           W3C")]
        [InlineData($"Unknown,                  W3C,                        Unknown,                        null,       false,                  false,              W3C,                    W3C")]

        [InlineData($"Unknown,                  W3C,                        Unknown,                        null,       true,                   true,               W3C,                    Default")]
        [InlineData($"W3C,                      Unknown,                    Unknown,                        null,       true,                   true,               W3C,                    W3C")]
        [InlineData($"Unknown,                  Unknown,                    W3C,                            null,       true,                   true,               W3C,                    W3C")]
        [InlineData($"Unknown,                  Unknown,                    Unknown,                        W3C,        true,                   true,               W3C,                    W3C")]
        [InlineData($"Unknown,                  Unknown,                    Unknown,                        null,       false,                  true,               W3C,                    W3C")]
        [InlineData($"W3C,                      Unknown,                    Unknown,                        NonW3C,     true,                   true,               W3C,                    W3C")]

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestIdFormats(string data)
        {
            RemoteExecutor.Invoke((d) => {

                //
                // Extract the data
                //
                string [] parts = d.Split(',');

                ActivityIdFormat defaultId = (ActivityIdFormat) Enum.Parse(typeof(ActivityIdFormat), parts[0].Trim());
                ActivityIdFormat idToForce = (ActivityIdFormat) Enum.Parse(typeof(ActivityIdFormat), parts[1].Trim());
                ActivityIdFormat parentFormat = (ActivityIdFormat) Enum.Parse(typeof(ActivityIdFormat), parts[2].Trim());
                string parentId = parts[3].Trim();
                if (parentId == "null")
                {
                    parentId = null;
                }
                else if (parentId == "W3C")
                {
                    parentId = "00-99d43cb30a4cdb4fbeee3a19c29201b0-e82825765f051b47-01";
                }

                bool defaultParentContext = bool.Parse(parts[4].Trim());
                bool checkTraceId         = bool.Parse(parts[5].Trim());

                ActivityIdFormat expectedCreateFormat = parts[6].Trim() == "Default" ? Activity.DefaultIdFormat : (ActivityIdFormat) Enum.Parse(typeof(ActivityIdFormat), parts[6].Trim());
                ActivityIdFormat expectedStartFormat  = parts[7].Trim() == "Default" ? Activity.DefaultIdFormat : (ActivityIdFormat) Enum.Parse(typeof(ActivityIdFormat), parts[7].Trim());

                using ActivitySource aSource = new ActivitySource("FormatIdSource");
                ActivityTraceId traceId = default;
                bool sampleCallbackIsInvoked = false;

                //
                //  Listener Creation
                //

                using ActivityListener listener = new ActivityListener();
                listener.ShouldListenTo = (activitySource) => object.ReferenceEquals(aSource, activitySource);
                listener.SampleUsingParentId = (ref ActivityCreationOptions<string> activityOptions) =>
                {
                    if (checkTraceId)
                        traceId = activityOptions.TraceId;

                    return ActivitySamplingResult.AllDataAndRecorded;
                };

                listener.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    if (checkTraceId)
                        traceId = activityOptions.TraceId;

                    return ActivitySamplingResult.AllDataAndRecorded;
                };

                ActivitySource.AddActivityListener(listener);

                // Creating another listener which provides Sample callback but not providing SampleUsingParentId callback.
                // This listener will confirm when creating activities with WC3 Ids, the Sample callback will always get called.
                using ActivityListener listener1 = new ActivityListener();
                listener1.ShouldListenTo = (activitySource) => object.ReferenceEquals(aSource, activitySource);
                listener1.Sample = (ref ActivityCreationOptions<ActivityContext> activityOptions) =>
                {
                    sampleCallbackIsInvoked = true;
                    if (checkTraceId)
                        traceId = activityOptions.TraceId;

                    return ActivitySamplingResult.AllDataAndRecorded;
                };

                ActivitySource.AddActivityListener(listener1);

                //
                //  Set the global Default Id Format
                //

                if (defaultId != ActivityIdFormat.Unknown)
                {
                    Activity.ForceDefaultIdFormat = true;
                    Activity.DefaultIdFormat = defaultId;
                }

                //
                // Create Parent Activity with specific Id Format
                //

                if (parentFormat != ActivityIdFormat.Unknown)
                {
                    Activity parent = new Activity("Root");
                    parent.SetIdFormat(parentFormat);
                    parent.Start();
                }

                //
                // Initialize the paren Context
                //

                ActivityContext parentContext = defaultParentContext ? default : new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), default, default);

                //
                // Create and Test ActivitySource.CreateActivity
                //

                Activity a = parentId == null ? aSource.CreateActivity("a", ActivityKind.Server, parentContext, default, default, idToForce) :
                                                aSource.CreateActivity("a", ActivityKind.Server, parentId, default, default, idToForce);

                Assert.NotNull(a);
                a.Start();

                Assert.Equal(expectedCreateFormat, a.IdFormat);
                if (checkTraceId)
                {
                    Assert.Equal(traceId, a.TraceId);
                }

                if (a.IdFormat == ActivityIdFormat.W3C)
                {
                    Assert.True(sampleCallbackIsInvoked);
                }

                a.Stop();

                //
                // Create and Test ActivitySource.StartActivity
                //

                a = parentId == null ? aSource.StartActivity("a", ActivityKind.Server, parentContext, default, default) :
                                       aSource.StartActivity("a", ActivityKind.Server, parentId, default, default);

                Assert.NotNull(a);

                Assert.Equal(expectedStartFormat, a.IdFormat);
                if (checkTraceId)
                {
                    Assert.Equal(traceId, a.TraceId);
                }

                a.Stop();

            }, data).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestActivitySourceFactoryCreate_VersionParameterDefaultsAndExplicitNullArePreserved()
        {
            RemoteExecutor.Invoke(() =>
            {
                using TestActivitySourceFactory factory = new TestActivitySourceFactory();

                using ActivitySource defaultVersion = factory.Create("Versioning.Source");
                using ActivitySource explicitEmpty = factory.Create("Versioning.Source", version: "");
                using ActivitySource explicitNull = factory.Create("Versioning.Source", version: null);
                using ActivitySource explicitValue = factory.Create("Versioning.Source", version: "1.0");

                // The default for the version parameter matches the direct ActivitySource(string) ctor convention: "".
                Assert.Equal(string.Empty, defaultVersion.Version);
                Assert.Equal(string.Empty, explicitEmpty.Version);

                // Explicit null must be preserved (not collapsed to ""), so callers can dedup against ActivitySourceOptions { Version = null }.
                Assert.Null(explicitNull.Version);

                Assert.Equal("1.0", explicitValue.Version);

                using ActivitySource baselineDirect = new ActivitySource("Versioning.Source");
                Assert.Equal(baselineDirect.Version, defaultVersion.Version);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestActivitySourceFactoryCreate_DoesNotMutateSharedOptions_UnderConcurrentCalls()
        {
            RemoteExecutor.Invoke(() =>
            {
                using TestActivitySourceFactory factory = new TestActivitySourceFactory();
                IEnumerable<KeyValuePair<string, object?>> originalTags = new[] { new KeyValuePair<string, object?>("k", "v") };
                ActivitySourceOptions sharedOptions = new ActivitySourceOptions("Shared.ConcurrentSource")
                {
                    Version = "1.0",
                    Tags = originalTags,
                    TelemetrySchemaUrl = "https://schema.test/concurrent",
                };

                Assert.Null(sharedOptions.Scope);

                Parallel.For(0, 2000, _ =>
                {
                    using ActivitySource source = factory.Create(sharedOptions);
                    Assert.Same(factory, source.Scope);
                });

                Assert.Equal("Shared.ConcurrentSource", sharedOptions.Name);
                Assert.Equal("1.0", sharedOptions.Version);
                Assert.Same(originalTags, sharedOptions.Tags);
                Assert.Equal("https://schema.test/concurrent", sharedOptions.TelemetrySchemaUrl);
                Assert.Null(sharedOptions.Scope);
            }).Dispose();
        }

        private sealed class TestActivitySourceFactory : ActivitySourceFactory
        {
            protected override ActivitySource CreateCore(ActivitySourceOptions options)
            {
                Assert.NotNull(options);
                Assert.Same(this, options.Scope);
                return new ActivitySource(options);
            }
        }

        public void Dispose() => Activity.Current = null;
    }
}
