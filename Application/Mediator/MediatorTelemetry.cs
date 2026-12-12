using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using System.Text;

namespace PulseFlow.Application.Mediator;

/// <summary>Traces and metrics for the mediator. Only used when a listener is attached (see <see cref="IsEnabled"/>).</summary>
internal static class MediatorTelemetry
{
    public const string Command = "command";
    public const string Query = "query";
    public const string Notification = "notification";
    public const string Stream = "stream";

    private const string KindTag = "pulseflow.request.kind";
    private const string TypeTag = "pulseflow.request.type";
    private const string OutcomeTag = "pulseflow.outcome";
    private const string ErrorTypeTag = "error.type";

    private static readonly string? Version = typeof(MediatorTelemetry).Assembly.GetName().Version?.ToString();

    private static readonly ActivitySource Source = new(PulseFlowDiagnostics.ActivitySourceName, Version);
    private static readonly Meter Meter = new(PulseFlowDiagnostics.MeterName, Version);

    // Readable names per request type, computed once: "CreateOrder", "IntegrationEventReceived<MediaReady>".
    private static readonly ConcurrentDictionary<Type, TypeNames> Names = new();

    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>(
        PulseFlowDiagnostics.RequestDurationMetric,
        unit: "s",
        description: "Duration of PulseFlow commands, queries, notifications and streams.");

    /// <summary>False when nobody listens: the mediator then takes its uninstrumented fast path.</summary>
    public static bool IsEnabled => Source.HasListeners() || Duration.Enabled;

    public static async ValueTask<TResult> Track<TResult>(string kind, Type requestType, Func<ValueTask<TResult>> run)
        where TResult : Result
    {
        using var activity = StartActivity(kind, requestType);
        var start = Stopwatch.GetTimestamp();
        try
        {
            var result = await run().ConfigureAwait(false);
            if (result.IsSuccess)
            {
                Complete(activity, kind, requestType, start, "success", null);
            }
            else
            {
                activity?.SetTag("pulseflow.error.code", result.Error.Code);
                Complete(activity, kind, requestType, start, "failure", result.Error.Type.ToString());
            }

            return result;
        }
        catch (Exception ex)
        {
            Fail(activity, kind, requestType, start, ex);
            throw;
        }
    }

    public static async ValueTask TrackNotification(Type notificationType, Func<ValueTask> run)
    {
        const string kind = Notification;
        var requestType = notificationType;
        using var activity = StartActivity(kind, requestType);
        var start = Stopwatch.GetTimestamp();
        try
        {
            await run().ConfigureAwait(false);
            Complete(activity, kind, requestType, start, "success", null);
        }
        catch (Exception ex)
        {
            Fail(activity, kind, requestType, start, ex);
            throw;
        }
    }

    public static async IAsyncEnumerable<T> TrackStream<T>(
        Type requestType,
        Func<IAsyncEnumerable<T>> create,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var activity = StartActivity(Stream, requestType);
        var start = Stopwatch.GetTimestamp();
        var items = 0;
        var completed = false;
        try
        {
            await foreach (var item in create().WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                items++;
                yield return item;
            }

            completed = true;
        }
        finally
        {
            activity?.SetTag("pulseflow.stream.items", items);
            // "incomplete": the handler threw, the consumer stopped early, or the enumeration was cancelled.
            Complete(activity, Stream, requestType, start, completed ? "success" : "incomplete", null);
        }
    }

    private static Activity? StartActivity(string kind, Type requestType)
    {
        if (!Source.HasListeners())
            return null;

        var names = NamesOf(requestType);
        var activity = Source.StartActivity($"{kind} {names.Short}", ActivityKind.Internal);
        if (activity is { IsAllDataRequested: true })
        {
            activity.SetTag(KindTag, kind);
            activity.SetTag(TypeTag, names.Full);
        }

        return activity;
    }

    private static void Fail(Activity? activity, string kind, Type requestType, long start, Exception exception)
    {
        activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
        activity?.SetTag("exception.type", exception.GetType().FullName);
        activity?.SetTag("exception.message", exception.Message);
        Complete(activity, kind, requestType, start, "exception", exception.GetType().FullName);
    }

    private static void Complete(Activity? activity, string kind, Type requestType, long start, string outcome, string? errorType)
    {
        activity?.SetTag(OutcomeTag, outcome);
        if (errorType is not null)
            activity?.SetTag(ErrorTypeTag, errorType);

        if (!Duration.Enabled)
            return;

        var tags = new TagList
        {
            { KindTag, kind },
            { TypeTag, NamesOf(requestType).Short },
            { OutcomeTag, outcome }
        };
        if (errorType is not null)
            tags.Add(ErrorTypeTag, errorType);

        Duration.Record(Stopwatch.GetElapsedTime(start).TotalSeconds, tags);
    }

    private static TypeNames NamesOf(Type type)
        => Names.GetOrAdd(type, static t => new TypeNames(FormatTypeName(t, full: false), FormatTypeName(t, full: true)));

    /// <summary>
    /// C#-like name of a type: <c>IntegrationEventReceived&lt;MediaReady&gt;</c> instead of <c>IntegrationEventReceived`1</c>
    /// (short), or with namespaces and without assembly names (full). Non-generic types keep <c>Type.Name</c> /
    /// <c>Type.FullName</c>.
    /// </summary>
    internal static string FormatTypeName(Type type, bool full)
    {
        if (type.IsArray)
            return FormatTypeName(type.GetElementType()!, full) + "[" + new string(',', type.GetArrayRank() - 1) + "]";

        if (!type.IsGenericType)
            return full ? type.FullName ?? type.Name : type.Name;

        var definition = type.GetGenericTypeDefinition();
        var name = StripArity(full ? definition.FullName ?? definition.Name : definition.Name);
        var arguments = type.GetGenericArguments();
        var formatted = new string[arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
            formatted[i] = FormatTypeName(arguments[i], full);

        return $"{name}<{string.Join(", ", formatted)}>";
    }

    // "Outer`1+Inner`2" -> "Outer+Inner"
    private static string StripArity(string name)
    {
        if (name.IndexOf('`') < 0)
            return name;

        var builder = new StringBuilder(name.Length);
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] == '`')
            {
                while (i + 1 < name.Length && char.IsDigit(name[i + 1]))
                    i++;
                continue;
            }

            builder.Append(name[i]);
        }

        return builder.ToString();
    }

    private sealed class TypeNames(string @short, string full)
    {
        public string Short { get; } = @short;
        public string Full { get; } = full;
    }
}
