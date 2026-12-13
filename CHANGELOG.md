# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).


## [2.2.0] - 2026-12-12

No API changes.

### Added
- **.NET 11**: the three packages also target `net11.0`; `net8.0`, `net9.0` and `net10.0` are unchanged. On `net11.0` the core package has no NuGet dependencies: the `Microsoft.Extensions.*` abstractions are part of the shared framework.
- Benchmarks run on `net11.0` (BenchmarkDotNet 0.16 preview, the first line that recognizes .NET 11). Results: `benchmarks/results/2.2.0-net11.md`.

### Fixed
- Telemetry: generic request types are named with their type arguments. Spans are called `notification IntegrationEventReceived<MediaReady>` instead of ``notification IntegrationEventReceived`1``; `pulseflow.request.type` is `Namespace.IntegrationEventReceived<Namespace.MediaReady>` on spans (it was the assembly-qualified `FullName`) and `IntegrationEventReceived<MediaReady>` on the histogram. Non-generic types keep the same names.
- `Error` equality compares `ValidationErrors` by value and in order (the compiler-generated record equality compared the list by reference, so two identical validation errors were not equal). `GetHashCode` is consistent with it. Setting `ValidationErrors` to `null` (e.g. with `with`) now yields an empty list.
- Dispatch plans (the cached "no behaviors / no processors" facts) are now kept in a `MediatorPlans` singleton registered by type, so each `ServiceProvider` has its own. Before, they lived in the `MediatorOptions` instance shared by every provider built from the same `IServiceCollection`: if a behavior was added to the collection between two builds, the second provider could skip it.

### Packaging
- `PackageReleaseNotes` describe this version and link to the changelog (NuGet showed the 2.0.0 notes for 2.1.0).
- `Directory.Build.props` version set to `2.2.0`; `release.yml` comment lists the three packages.
- `release.yml` publishes with nuget.org Trusted Publishing (GitHub OIDC, no long-lived API key), like PulseAuth and PulseBus; it checks that the tag is on `main` and that the CHANGELOG has the version, and creates the GitHub release with these notes.
- Removed `VALIDATION_REPORT.md` (written for 1.2.0; it described code that no longer exists).
- Tests for `MapCommand` with PUT (body) and DELETE (route).

## [2.1.0] - 2026-09-26

### Added
- `ISender` (commands, queries, streams) and `IPublisher` (notifications). `IMediator` implements both and `AddMediator` registers them with the mediator lifetime. Binary compatible with 2.0.
- `IRequestExceptionHandler<TRequest, TResponse>` and `ExceptionHandlingResult<TResponse>`: turn exceptions thrown by a handler into a response (e.g. a typed `Error.Conflict`) or let them propagate. Caller cancellations are never passed to them. Discovered by `AddMediator`; open generic ones registered with `AddRequestExceptionHandler`.
- `AddPipelineBehavior`, `AddCommandBehavior` and `AddQueryBehavior` overloads with a `ServiceLifetime`, so stateless behaviors can be singletons.
- Performance: dispatch plans are now kept per container, one per request type, together with what they learned about its pipeline (no behaviors, no processors). A call costs one dictionary lookup instead of two, pipelines with behaviors no longer look up their cached facts in a dictionary, the outermost behavior is invoked without an extra delegate, and publishing to a single handler skips the strategy machinery.
- Performance: once a request is known to have no behaviors, processors nor exception handlers in a container, dispatch takes a single cache lookup before calling the handler; general and command/query-specific behavior lists are cached independently (a pipeline with only general behaviors no longer resolves an empty specific list on every call); `Publish` no longer copies the handler array.
- `benchmarks/PulseFlow.Benchmarks`: BenchmarkDotNet comparison with MediatR 14 and Mediator 3 (send, send + behaviors, publish, stream, startup) with time, ratio, rank, GC and allocation metrics; markdown/HTML/JSON exports. CI runs it as a dry smoke test and the `Benchmarks` workflow runs it on demand.

## [2.0.0] - 2026-09-26

Upgrading from 1.x? See [MIGRATION.md](MIGRATION.md).

### Packaging
- New package **PulseFlow.FluentValidation** containing `FluentValidationBehavior` and `AddFluentValidationIntegration()` (same namespaces as before). The core package no longer depends on FluentValidation.
- Core dependencies reduced to `Microsoft.Extensions.DependencyInjection.Abstractions` and `Microsoft.Extensions.Logging.Abstractions`, at 8.0.0 / 9.0.0 / 10.0.0 per target framework (fixes NU1605 downgrade errors in apps pinned to 8.x or 9.x).
- Source Link, embedded untracked sources, `.snupkg` symbol packages, deterministic and CI builds, package validation across target frameworks.
- Shared package metadata in `Directory.Build.props`; repository URLs now point to github.com/ffamaximus/PulseFlow.
- GitHub Actions: `ci.yml` (build + tests on Linux and Windows for net8.0/net9.0/net10.0, packs on every push) and `release.yml` (publishes both packages to NuGet when a `v*` tag is pushed).
- New package **PulseFlow.AspNetCore** (see Added).

### Added
- `ICommand<TResponse>` / `ICommandHandler<TCommand, TResponse>`: commands that return a value (e.g. the id of a created entity).
- `IBaseCommand` / `IBaseQuery` markers, and CQRS-aware behaviors: `ICommandPipelineBehavior<,>` (commands only) and `IQueryPipelineBehavior<,>` (queries only). Registration helpers `AddPipelineBehavior`, `AddCommandBehavior`, `AddQueryBehavior`.
- `Error` record (`Code`, `Message`, `ErrorType`, `ValidationErrors`, `ToValidationDictionary()`) and `ErrorType` enum (serialized as a string).
- System.Text.Json converter for `Result` / `Result<T>` (`{ isSuccess, value | error }`), for both serialization and deserialization.
- `RequestValidationResult.AddError(property, message)`.
- `Result`: implicit conversions from `Error` and from `T`, `Match`, `Map`, `Bind`, nullable annotations (`Error` is non-null when `IsFailure`), cached `Result.Ok()`.
- `IFailureFactory<TSelf>` so behaviors can create failed results without reflection.
- `MediatorOptions` with `PublishStrategy` (`Sequential` by default, `Parallel`, `StopOnException`), configurable through the new `AddMediator(Action<MediatorOptions>, params Assembly[])` overload.
- `IDomainEventDispatcher` interface; `DispatchAsync` now accepts a `CancellationToken`.
- `Result<T>.ValueOrDefault`.
- Test project `tests/PulseFlow.Tests` (xUnit, net8.0/net9.0/net10.0).
- New package **PulseFlow.AspNetCore**:
  - `MapCommand<TCommand>`, `MapCommand<TCommand, TResponse>` (optional `201 Created` with `Location`) and `MapQuery<TQuery, TResponse>` minimal API endpoints. POST/PUT/PATCH bind the JSON body; GET/DELETE bind route and query string. They return `RouteHandlerBuilder` and declare OpenAPI response metadata.
  - `Result.ToHttpResult()`, `Result<T>.ToHttpResult()`, `ToCreatedHttpResult(location)` and `Error.ToHttpResult()` for hand-written endpoints.
  - Errors become RFC 9457 ProblemDetails (`HttpValidationProblemDetails` for validation) with `errorCode` / `errorType` extensions, written through `IProblemDetailsService` when `AddProblemDetails()` is registered.
  - `AddPulseFlowHttp(options)` to customize the status code per `ErrorType` and the extensions.
- `IRequestPreProcessor<TRequest>` and `IRequestPostProcessor<TRequest, TResponse>` (`ValueTask`), run around the handler inside the behaviors. Closed implementations are discovered by `AddMediator`; open generic ones are registered with `AddRequestPreProcessor` / `AddRequestPostProcessor`.
- `IStreamPipelineBehavior<TRequest, TResponse>` and `StreamHandlerDelegate<TResponse>` for stream queries, registered with `AddStreamBehavior`.
- `MediatorOptions.HandlerLifetime` (default `Transient`) and `MediatorOptions.MediatorLifetime` (default `Scoped`).
- Built-in observability with the standard .NET APIs (no new dependency):
  - `ActivitySource` "PulseFlow": one span per command, query, notification and stream (`command CreateOrder`, ...), nested under the current activity, with `pulseflow.request.kind`, `pulseflow.request.type`, `pulseflow.outcome`, `error.type`, `pulseflow.error.code` and `pulseflow.stream.items` tags. Exceptions mark the span as error; failed `Result`s are tagged but not marked as errors.
  - `Meter` "PulseFlow" with the `pulseflow.request.duration` histogram (seconds).
  - `PulseFlowDiagnostics` constants to register them: `AddSource(PulseFlowDiagnostics.ActivitySourceName)`, `AddMeter(PulseFlowDiagnostics.MeterName)`.
  - When no listener is attached the mediator keeps its uninstrumented fast path (no allocations added).

### Changed
- **Breaking:** handlers, behaviors, notification and domain event handlers use `ValueTask` instead of `Task`; `IMediator.Send`/`Publish` return `ValueTask`.
- **Breaking:** `IPipelineBehavior.Handle(request, next, ct)` with `RequestHandlerDelegate<TResponse>` (same shape as MediatR / Mediator).
- **Breaking:** `Result.Error` is an `Error` instead of `string`. `Result.Fail(string)` is kept as a shortcut.
- **Breaking:** `IMediator.CreateStream(query)` returns `IAsyncEnumerable<T>` directly (replaces `Task<IAsyncEnumerable<T>> Send(streamQuery)`).
- **Breaking:** validation behaviors return `Error.Validation(failures)` instead of a JSON string, and require `Result`/`Result<T>` responses.
- **Breaking:** `IValidator<T>` → `IRequestValidator<T>`, `ValidationResult` → `RequestValidationResult`, `ValidationFailure` → `ValidationError` (record); `Error.ValidationFailures` → `Error.ValidationErrors`. Avoids ambiguous references when FluentValidation is imported in the same file.
- **Breaking (removed):** `Unit` and `ValidationException` were public but never used by the pipeline. `IRequestPreProcessor` / `IRequestPostProcessor` were redesigned: `ValueTask`-based and actually invoked by the pipeline (see Added).
- `FluentValidationBehavior` uses the FluentValidation API directly and validates asynchronously (`MustAsync` rules no longer throw).
- No delegate allocation when a request has no behaviors.
- `ExceptionBehavior` no longer logs cancellations as errors; `PerformanceBehavior` also measures failed requests.
- **Breaking:** `Publish` runs handlers sequentially by default instead of in parallel. Every handler runs; one failure is rethrown as-is, several are thrown as `AggregateException`.
- **Breaking:** `Result<T>.Value` throws `InvalidOperationException` when the result is a failure (it used to return `default`). Serialization is handled by the new JSON converter, so a failed result serializes without touching `Value`.
- **Breaking:** `ValueObject` equality now also compares the concrete type; added `==`, `!=` and `IEquatable<ValueObject>`.
- `AddMediator` also scans `IStreamQueryHandler<,>`, `INotificationHandler<>` and `IDomainEventHandler<>`, registers `IDomainEventDispatcher`, uses `TryAdd*` (idempotent) and skips open generic handler classes.
- `DomainEventDispatcher` uses cached typed wrappers instead of `dynamic`.
- Performance: requests whose pipeline has no behaviors or processors are remembered per container, so later calls skip resolving them from DI and go straight to the handler.

### Fixed
- `Publish` with `Parallel`: a handler throwing synchronously prevented the remaining handlers from starting.
- Notification and stream query handlers were never registered by `AddMediator`.
- `DomainEventDispatcher` failed with `internal` handlers or explicit interface implementations.
- Command, query and stream wrappers shared one cache keyed only by request type.
- `Send(IStreamQuery)` was declared `async` without awaiting (CS1998).

## [1.2.0] - 2026-05-29

### Changed
- `AddFluentValidationIntegration` registers `FluentValidationBehavior<,>` by its short type name (internal cleanup, no functional change).

## [1.1.0] - 2026-05-28

### Added
- Public overload `AddMediator(this IServiceCollection, params Assembly[]?)` that accepts assemblies to scan (previously the overload was private). This allows consumers to call `services.AddMediator(Assembly.GetExecutingAssembly())` from `Program.cs`.
- Automatic discovery and registration of `IValidator<>` implementations when using `AddMediator(Assembly...)`, so validators discovered in scanned assemblies are registered into DI and can be resolved by `ValidationBehavior`.

### Changed
- Documentation: Updated README to show how to register `ValidationBehavior` as an `IPipelineBehavior<,>` and to document the `AddMediator(Assembly...)` overload and the automatic validator discovery behavior.

### Fixed
- Adjusted `ServiceCollectionExtensions` visibility and registration logic so that pipeline behaviors and validators can be resolved properly at runtime.

## [1.0.0] - 2026-05-13

### Added
- Support for Stream Queries: Added `IStreamQuery<TResponse>`, `IStreamQueryHandler<TQuery, TResponse>`, and `Send<TResponse>(IStreamQuery<TResponse>)` method in `IMediator` and `Mediator` for handling asynchronous data streams.
- Dependency on `Microsoft.Extensions.Logging` for improved logging in behaviors.

### Changed
- Optimized notification publishing: `PublishWrapper` now executes handlers in parallel using `Task.WhenAll` for better performance when multiple handlers are present.
- Updated `ExceptionBehavior` and `PerformanceBehavior` to use `ILogger` instead of `Console.WriteLine` for structured logging.
- Improved namespace consistency in behavior classes.

### Fixed
- Corrected compilation issues related to stream query pipeline handling.

### Notes
- Stream queries do not currently apply pipeline behaviors to simplify implementation. Behaviors can be added in future versions if needed.


