using System.Collections.Concurrent;

namespace PulseFlow.Application.Mediator;

/// <summary>
/// Dispatch plans of one container: per request type, the wrapper that invokes the handler plus what it has learned
/// about the pipeline of that request in this container (e.g. "no behaviors"). One dictionary lookup per call.
/// </summary>
/// <remarks>
/// <c>AddMediator</c> registers it as a singleton by type, so every <see cref="IServiceProvider"/> built from the same
/// <c>IServiceCollection</c> gets its own instance: what one container learns never leaks into another, even when
/// behaviors are added to the collection between two builds. (Notifications keep a static cache in
/// <see cref="Mediator"/>: their wrappers have no per-container state.)
/// </remarks>
internal sealed class MediatorPlans
{
    public ConcurrentDictionary<Type, object> CommandPlans { get; } = new();
    public ConcurrentDictionary<Type, object> CommandWithResponsePlans { get; } = new();
    public ConcurrentDictionary<Type, object> QueryPlans { get; } = new();
    public ConcurrentDictionary<Type, object> StreamPlans { get; } = new();
}
