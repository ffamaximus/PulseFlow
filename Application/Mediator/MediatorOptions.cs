using Microsoft.Extensions.DependencyInjection;

namespace PulseFlow.Application.Mediator;

/// <summary>
/// Options for <see cref="Mediator"/>. Configure them through
/// <c>services.AddMediator(options =&gt; ..., assemblies)</c>.
/// </summary>
public sealed class MediatorOptions
{
    /// <summary>
    /// How <see cref="IMediator.Publish{TNotification}"/> runs notification handlers.
    /// Defaults to <c>PublishStrategy.Sequential</c>, which is safe with scoped
    /// dependencies such as an EF Core <c>DbContext</c>.
    /// </summary>
    public PublishStrategy PublishStrategy { get; set; } = PublishStrategy.Sequential;

    /// <summary>
    /// Lifetime used by <c>AddMediator</c> for the handlers, processors and validators it discovers.
    /// Default <see cref="ServiceLifetime.Transient"/>. Must be set in the same <c>AddMediator</c> call that scans the assemblies.
    /// </summary>
    public ServiceLifetime HandlerLifetime { get; set; } = ServiceLifetime.Transient;

    /// <summary>
    /// Lifetime of <see cref="IMediator"/>. Default <see cref="ServiceLifetime.Scoped"/>, so handlers can depend on
    /// scoped services (e.g. a <c>DbContext</c>). Use <see cref="ServiceLifetime.Transient"/> to inject the mediator into
    /// singletons such as hosted services (then resolve it inside a scope). <see cref="ServiceLifetime.Singleton"/> is only
    /// safe when no handler, behavior or processor depends on scoped services.
    /// </summary>
    public ServiceLifetime MediatorLifetime { get; set; } = ServiceLifetime.Scoped;

    // Only used by a Mediator created by hand in a container where AddMediator was not called. Containers configured
    // with AddMediator use their own MediatorPlans singleton, so two containers built from the same IServiceCollection
    // (and therefore sharing this options instance) never share dispatch plans.
    internal MediatorPlans FallbackPlans { get; } = new();
}
