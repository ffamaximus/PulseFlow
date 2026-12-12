# Migrating from MediatR to PulseFlow

This guide moves an application from **MediatR 12–14** to **PulseFlow 2.1+**. Most of the work is mechanical:
PulseFlow keeps MediatR's shapes (`IMediator`, `ISender`, `IPublisher`, `IPipelineBehavior` with `next`,
notifications, streams, pre/post processors) and adds commands vs. queries, typed results and validation.

Typical effort: an afternoon for a small/medium API, most of it find & replace. You can also migrate feature by
feature: both libraries can run side by side (see [Incremental migration](#incremental-migration)).

**Why migrate?**

- MIT license: no license key, no commercial terms.
- Faster and lighter than MediatR in every scenario we measure: 1.8x on send, 1.3–1.8x with behaviors, 5x on
  publish, 2.4x on streams, 1.7x on cold start, with less memory ([benchmarks](benchmarks/README.md), reproducible).
- Built in: `Result` / `Error`, validation without exceptions, ASP.NET Core endpoints with ProblemDetails,
  OpenTelemetry, command-only and query-only behaviors.

---

## Contents

1. [Packages and registration](#1-packages-and-registration)
2. [Requests: commands and queries](#2-requests-commands-and-queries)
3. [Handlers](#3-handlers)
4. [Returning failures: `Result` and `Error`](#4-returning-failures-result-and-error)
5. [Sending requests](#5-sending-requests)
6. [Notifications](#6-notifications)
7. [Streams](#7-streams)
8. [Pipeline behaviors](#8-pipeline-behaviors)
9. [Pre/post processors and exception handlers](#9-prepost-processors-and-exception-handlers)
10. [Validation](#10-validation)
11. [ASP.NET Core endpoints](#11-aspnet-core-endpoints)
12. [Unit tests and mocks](#12-unit-tests-and-mocks)
13. [Differences to watch](#13-differences-to-watch)
14. [Incremental migration](#incremental-migration)
15. [Find & replace cheat sheet](#find--replace-cheat-sheet)

---

## 1. Packages and registration

```bash
dotnet remove package MediatR
dotnet add package PulseFlow
dotnet add package PulseFlow.AspNetCore        # optional: endpoints + ProblemDetails
dotnet add package PulseFlow.FluentValidation  # optional: if you use FluentValidation
```

**MediatR**
```csharp
builder.Services.AddMediatR(cfg =>
{
    cfg.LicenseKey = "...";
    cfg.RegisterServicesFromAssemblyContaining<CreateOrderHandler>();
    cfg.AddOpenBehavior(typeof(LoggingBehavior<,>));
    cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
    cfg.NotificationPublisher = new TaskWhenAllPublisher();
    cfg.Lifetime = ServiceLifetime.Scoped;
});
```

**PulseFlow**
```csharp
using PulseFlow.Application.Mediator;

builder.Services.AddMediator(o =>
{
    o.PublishStrategy = PublishStrategy.Parallel;   // only if you used TaskWhenAllPublisher (see §6)
    o.HandlerLifetime = ServiceLifetime.Transient;  // default
    o.MediatorLifetime = ServiceLifetime.Scoped;    // default
}, typeof(CreateOrderHandler).Assembly);

builder.Services.AddPipelineBehavior(typeof(LoggingBehavior<,>));
builder.Services.AddFluentValidationIntegration();  // replaces your ValidationBehavior (see §10)
```

`AddMediator` scans the assemblies and registers command, query, stream, notification and domain event handlers,
validators, pre/post processors and exception handlers, plus `IMediator`, `ISender` and `IPublisher`. No license key.

| MediatR configuration | PulseFlow |
|---|---|
| `RegisterServicesFromAssembly(asm)` / `...Containing<T>()` | `AddMediator(asm)` / `AddMediator(typeof(T).Assembly)` |
| `AddOpenBehavior(typeof(B<,>))` | `services.AddPipelineBehavior(typeof(B<,>))` |
| `AddBehavior<IPipelineBehavior<Req, Res>, B>()` | `services.AddTransient<IPipelineBehavior<Req, Result<Res>>, B>()` |
| `AddOpenRequestPreProcessor(typeof(P<>))` | `services.AddRequestPreProcessor(typeof(P<>))` |
| `AddOpenRequestPostProcessor(typeof(P<,>))` | `services.AddRequestPostProcessor(typeof(P<,>))` |
| `AddOpenStreamBehavior(typeof(S<,>))` | `services.AddStreamBehavior(typeof(S<,>))` |
| `NotificationPublisher = new ForeachAwaitPublisher()` (default) | `PublishStrategy.StopOnException` (see §6) |
| `NotificationPublisher = new TaskWhenAllPublisher()` | `PublishStrategy.Parallel` |
| `Lifetime = ServiceLifetime.X` | `HandlerLifetime` and `MediatorLifetime` |
| `LicenseKey` | not needed |

---

## 2. Requests: commands and queries

MediatR has one kind of request. PulseFlow distinguishes **commands** (change state) and **queries** (read state), so
behaviors can target one or the other (§8). Pick by intent:

| MediatR | PulseFlow | Handler returns |
|---|---|---|
| `IRequest` (no response) | `ICommand` | `Result` |
| `IRequest<TResponse>` that changes state | `ICommand<TResponse>` | `Result<TResponse>` |
| `IRequest<TResponse>` that only reads | `IQuery<TResponse>` | `Result<TResponse>` |
| `IStreamRequest<T>` | `IStreamQuery<T>` | `IAsyncEnumerable<T>` |
| `INotification` | `INotification` | — |

```csharp
// MediatR
public record CreateOrder(string Product) : IRequest<Guid>;
public record GetOrder(Guid Id) : IRequest<OrderDto?>;
public record CancelOrder(Guid Id) : IRequest;

// PulseFlow
using PulseFlow.Application.Commands;
using PulseFlow.Application.Queries;

public record CreateOrder(string Product) : ICommand<Guid>;
public record GetOrder(Guid Id) : IQuery<OrderDto>;     // no more nullable "not found"
public record CancelOrder(Guid Id) : ICommand;
```

---

## 3. Handlers

Three changes: the interface name, `Task` → `ValueTask`, and the return type wrapped in `Result`.

**MediatR**
```csharp
public class CreateOrderHandler(AppDbContext db) : IRequestHandler<CreateOrder, Guid>
{
    public async Task<Guid> Handle(CreateOrder request, CancellationToken ct)
    {
        var order = Order.Create(request.Product);
        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        return order.Id;
    }
}

public class CancelOrderHandler(AppDbContext db) : IRequestHandler<CancelOrder>
{
    public async Task Handle(CancelOrder request, CancellationToken ct) { /* ... */ }
}
```

**PulseFlow**
```csharp
using PulseFlow.Application;
using PulseFlow.Application.Commands;

public class CreateOrderHandler(AppDbContext db) : ICommandHandler<CreateOrder, Guid>
{
    public async ValueTask<Result<Guid>> Handle(CreateOrder command, CancellationToken ct)
    {
        var order = Order.Create(command.Product);
        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        return order.Id;                       // implicit Guid -> Result<Guid>
    }
}

public class CancelOrderHandler(AppDbContext db) : ICommandHandler<CancelOrder>
{
    public async ValueTask<Result> Handle(CancelOrder command, CancellationToken ct)
    {
        /* ... */
        return Result.Ok();
    }
}
```

| MediatR | PulseFlow |
|---|---|
| `IRequestHandler<TReq, TRes>` (writes) | `ICommandHandler<TCmd, TRes>` |
| `IRequestHandler<TReq, TRes>` (reads) | `IQueryHandler<TQuery, TRes>` |
| `IRequestHandler<TReq>` | `ICommandHandler<TCmd>` |
| `Task<TRes> Handle(...)` | `ValueTask<Result<TRes>> Handle(...)` |
| `Task Handle(...)` | `ValueTask<Result> Handle(...)` |
| `return value;` | `return value;` (implicit conversion, in `async` methods) |
| `return Task.FromResult(value);` | `return ValueTask.FromResult<Result<T>>(value);` |
| `return Unit.Value;` / `Task.CompletedTask` | `return Result.Ok();` |

---

## 4. Returning failures: `Result` and `Error`

With MediatR, "not found" is usually `null`, and business rule violations are exceptions caught by middleware.
In PulseFlow they are typed errors the caller can inspect, map to HTTP and see in telemetry.

**MediatR**
```csharp
public async Task<OrderDto?> Handle(GetOrder request, CancellationToken ct)
    => await db.Orders.Where(o => o.Id == request.Id).Select(ToDto).FirstOrDefaultAsync(ct);

public async Task<Guid> Handle(CreateOrder request, CancellationToken ct)
{
    if (await db.Orders.AnyAsync(o => o.Product == request.Product, ct))
        throw new ConflictException("Order already exists");   // caught by a middleware
    ...
}
```

**PulseFlow**
```csharp
public async ValueTask<Result<OrderDto>> Handle(GetOrder query, CancellationToken ct)
    => await db.Orders.Where(o => o.Id == query.Id).Select(ToDto).FirstOrDefaultAsync(ct) is { } order
        ? order
        : Error.NotFound("Order.NotFound", $"Order {query.Id} does not exist.");

public async ValueTask<Result<Guid>> Handle(CreateOrder command, CancellationToken ct)
{
    if (await db.Orders.AnyAsync(o => o.Product == command.Product, ct))
        return Error.Conflict("Order.Duplicate", "Order already exists.");
    ...
}
```

`ErrorType`: `Failure`, `Validation`, `NotFound`, `Conflict`, `Unauthorized`, `Forbidden`. Keep throwing for truly
unexpected situations (bugs, infrastructure down); use `Error` for expected outcomes. Custom exception middleware for
`NotFoundException`, `ConflictException`, etc. can usually be deleted once handlers return errors.

---

## 5. Sending requests

`IMediator`, `ISender` and `IPublisher` keep their names (namespace `PulseFlow.Application.Mediator`). The call is the
same; the result is a `Result`.

```csharp
// MediatR
Guid id = await sender.Send(new CreateOrder("book"), ct);
OrderDto? order = await sender.Send(new GetOrder(id), ct);

// PulseFlow
Result<Guid> created = await sender.Send(new CreateOrder("book"), ct);
if (created.IsFailure)
    return created.Error;                 // or created.Match(...), .Map(...), .ToHttpResult() (§11)

Result<OrderDto> order = await sender.Send(new GetOrder(created.Value), ct);
```

- `Send` returns `ValueTask<...>`: `await` it once. If you need `Task.WhenAll`, call `.AsTask()`.
- `Result<T>.Value` throws on a failed result; check `IsSuccess` or use `ValueOrDefault`.
- There is no `Send(object)`: send the typed request.

---

## 6. Notifications

```csharp
// MediatR
public record OrderPlaced(Guid Id) : INotification;
public class SendEmail : INotificationHandler<OrderPlaced>
{
    public Task Handle(OrderPlaced n, CancellationToken ct) => Task.CompletedTask;
}

// PulseFlow
using PulseFlow.Application.Mediator;

public record OrderPlaced(Guid Id) : INotification;
public class SendEmail : INotificationHandler<OrderPlaced>
{
    public ValueTask Handle(OrderPlaced n, CancellationToken ct) => ValueTask.CompletedTask;
}

await publisher.Publish(new OrderPlaced(id), ct);
```

**Publish strategy — read this one.** MediatR's default `ForeachAwaitPublisher` runs handlers one by one and **stops
at the first exception**. PulseFlow's default `Sequential` runs them one by one and **runs every handler even if one
fails**, then rethrows (one failure as-is, several as `AggregateException`).

| You want | PulseFlow |
|---|---|
| Exactly MediatR's default behavior | `o.PublishStrategy = PublishStrategy.StopOnException` |
| Every handler runs, errors reported at the end (recommended) | `PublishStrategy.Sequential` (default) |
| `TaskWhenAllPublisher` | `PublishStrategy.Parallel` (do not use with a shared `DbContext`) |

Notifications are dispatched to handlers of the **exact** notification type. If you relied on MediatR invoking a
handler of a base type or of `INotification` for every notification, register those handlers per concrete type or
publish from a behavior.

---

## 7. Streams

```csharp
// MediatR
public record ExportOrders : IStreamRequest<OrderDto>;
public class ExportOrdersHandler : IStreamRequestHandler<ExportOrders, OrderDto> { ... }

// PulseFlow
public record ExportOrders : IStreamQuery<OrderDto>;
public class ExportOrdersHandler : IStreamQueryHandler<ExportOrders, OrderDto>
{
    public async IAsyncEnumerable<OrderDto> Handle(ExportOrders query, [EnumeratorCancellation] CancellationToken ct) { ... }
}

await foreach (var order in mediator.CreateStream(new ExportOrders(), ct)) { ... }   // same call as MediatR
```

---

## 8. Pipeline behaviors

Same parameter order as MediatR; `Task` becomes `ValueTask` and `TResponse` is always `Result` or `Result<T>`.

**MediatR**
```csharp
public class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        logger.LogInformation("Handling {Request}", typeof(TRequest).Name);
        return await next(ct);
    }
}
```

**PulseFlow**
```csharp
public class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
{
    public async ValueTask<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        logger.LogInformation("Handling {Request}", typeof(TRequest).Name);
        return await next();                  // next takes no arguments
    }
}

builder.Services.AddPipelineBehavior(typeof(LoggingBehavior<,>), ServiceLifetime.Singleton); // stateless: singleton is fastest
```

New possibilities you can use while migrating:

```csharp
// Only for commands (MediatR needs "if (request is ICommand)" checks for this)
public class TransactionBehavior<TCommand, TResponse>(AppDbContext db)
    : ICommandPipelineBehavior<TCommand, TResponse>
    where TCommand : IBaseCommand
    where TResponse : Result                   // inspect the outcome without reflection
{
    public async ValueTask<TResponse> Handle(TCommand request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var response = await next();
        if (response.IsSuccess)
            await tx.CommitAsync(ct);
        return response;
    }
}

builder.Services.AddCommandBehavior(typeof(TransactionBehavior<,>));
builder.Services.AddQueryBehavior(typeof(CachingBehavior<,>));     // only for queries
```

To short-circuit with a failure (authorization, feature flags...) constrain `TResponse : IFailureFactory<TResponse>`
and return `TResponse.CreateFailure(Error.Forbidden(...))`.

---

## 9. Pre/post processors and exception handlers

| MediatR | PulseFlow |
|---|---|
| `IRequestPreProcessor<TReq>`: `Task Process(req, ct)` | `IRequestPreProcessor<TReq>`: `ValueTask Process(req, ct)` |
| `IRequestPostProcessor<TReq, TRes>`: `Task Process(req, res, ct)` | `IRequestPostProcessor<TReq, TRes>`: `ValueTask Process(req, res, ct)` (`res` is the `Result`, also on failures) |
| `IRequestExceptionHandler<TReq, TRes, TException>` + `state.SetHandled(response)` | `IRequestExceptionHandler<TReq, TRes>` returning `ExceptionHandlingResult<TRes>.Handle(response)` or `.NotHandled` |
| `IRequestExceptionAction<TReq, TException>` | A behavior with `try/catch` around `await next()` |

```csharp
// PulseFlow: turn a concurrency exception into a typed Conflict for every command and query
public class ConcurrencyToConflict<TRequest, TResponse> : IRequestExceptionHandler<TRequest, TResponse>
    where TResponse : IFailureFactory<TResponse>
{
    public ValueTask<ExceptionHandlingResult<TResponse>> Handle(TRequest request, Exception exception, CancellationToken ct)
        => ValueTask.FromResult(exception is DbUpdateConcurrencyException
            ? ExceptionHandlingResult<TResponse>.Handle(TResponse.CreateFailure(
                Error.Conflict("Concurrency", "The data was modified by someone else.")))
            : ExceptionHandlingResult<TResponse>.NotHandled);
}

builder.Services.AddRequestExceptionHandler(typeof(ConcurrencyToConflict<,>));
```

The exception type filter lives inside `Handle` (PulseFlow has no `TException` parameter). Closed processors and
exception handlers are discovered by `AddMediator`; open generic ones use the `Add...` helpers shown.

---

## 10. Validation

The usual MediatR setup is a hand-written `ValidationBehavior` that throws `ValidationException`, plus a middleware
that converts it to a 400. With PulseFlow you delete both.

**MediatR (typical)**
```csharp
public class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        var failures = (await Task.WhenAll(validators.Select(v => v.ValidateAsync(request, ct))))
            .SelectMany(r => r.Errors).Where(f => f != null).ToList();
        if (failures.Count != 0)
            throw new ValidationException(failures);
        return await next(ct);
    }
}
// + exception middleware mapping ValidationException to 400
```

**PulseFlow**
```csharp
builder.Services.AddValidatorsFromAssemblyContaining<CreateOrderValidator>(); // FluentValidation, unchanged
builder.Services.AddFluentValidationIntegration();                           // PulseFlow.FluentValidation
```

Your FluentValidation validators stay exactly as they are (async rules included). When validation fails the handler
is not called and the caller gets `Result` with `Error.Type == ErrorType.Validation` and `Error.ValidationErrors`;
PulseFlow.AspNetCore turns it into a `400 ValidationProblem` automatically.

---

## 11. ASP.NET Core endpoints

**MediatR**
```csharp
app.MapPost("/orders", async (CreateOrder cmd, ISender sender, CancellationToken ct) =>
{
    var id = await sender.Send(cmd, ct);
    return Results.Created($"/orders/{id}", id);
});

app.MapGet("/orders/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
    await sender.Send(new GetOrder(id), ct) is { } order ? Results.Ok(order) : Results.NotFound());
```

**PulseFlow** (`PulseFlow.AspNetCore`)
```csharp
using PulseFlow.AspNetCore;

builder.Services.AddProblemDetails();

app.MapCommand<CreateOrder, Guid>("/orders", id => $"/orders/{id}");   // 201 + Location, errors -> ProblemDetails
app.MapQuery<GetOrder, OrderDto>("/orders/{id}");                      // 200, NotFound -> 404 ProblemDetails

// Hand-written endpoints keep working, one call maps any Result:
app.MapPut("/orders/{id:guid}", async (Guid id, RenameBody body, ISender sender, CancellationToken ct) =>
    (await sender.Send(new RenameOrder(id, body.Name), ct)).ToHttpResult());
```

Status codes: `Validation` 400, `Failure` 400, `NotFound` 404, `Conflict` 409, `Unauthorized` 401, `Forbidden` 403
(configurable with `AddPulseFlowHttp`). Every ProblemDetails carries `errorCode` and `errorType`.

Controllers: return `result.ToHttpResult()` from minimal-API style actions, or map `result.Error.Type` to
`ActionResult` in a small base-controller helper.

---

## 12. Unit tests and mocks

Handlers are plain classes: call `Handle` directly and assert on the `Result`.

```csharp
var result = await new CreateOrderHandler(db).Handle(new CreateOrder("book"), CancellationToken.None);

Assert.True(result.IsSuccess);
Assert.Equal(ErrorType.Conflict, (await handler.Handle(duplicate, default)).Error!.Type);
```

Mocking `ISender` (`ValueTask` instead of `Task`):

```csharp
// Moq (4.16+)
sender.Setup(s => s.Send(It.IsAny<GetOrder>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(Result<OrderDto>.Ok(dto));

// NSubstitute
sender.Send(Arg.Any<GetOrder>(), Arg.Any<CancellationToken>())
      .Returns(new ValueTask<Result<OrderDto>>(Result<OrderDto>.Ok(dto)));
```

---

## 13. Differences to watch

| Topic | MediatR | PulseFlow | What to do |
|---|---|---|---|
| Default publish | Stops at the first failing handler | Runs every handler, then rethrows | Use `StopOnException` for identical behavior |
| Polymorphic notifications | Handlers of base types can receive derived notifications | Exact notification type only | Register handlers per concrete notification |
| Generic requests (`MyQuery<T>`) | Supported | Not supported (open generic handlers are skipped by scanning) | Use concrete request types |
| `Send(object)` | Available | Not available | Send the typed request |
| Return type | Whatever the handler returns (`T`, `T?`) | `Result` / `Result<T>` | Map `null` to `Error.NotFound`, domain exceptions to `Error.*` |
| `Task` vs `ValueTask` | `Task` | `ValueTask` | Await once; `.AsTask()` for `Task.WhenAll` |
| Behavior `next` | `next()` or `next(ct)` | `next()` | Remove the token argument |
| Exception handlers | Generic on `TException` | Filter inside `Handle` | `if (exception is X)` |
| Default lifetimes | Transient | Scoped mediator, transient handlers | Usually nothing |
| License | Commercial (key required in production) | MIT | Remove the license key |
| .NET Framework / netstandard2.0 | Supported | .NET 8, 9, 10 and 11 only | Stay on MediatR for legacy targets |

---

## Incremental migration

Both libraries can live in the same application, so large codebases can migrate one feature (or one folder) at a time:

```csharp
builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<LegacyHandler>());
builder.Services.AddMediator(typeof(NewFeatureHandler).Assembly);
```

- They use different namespaces (`MediatR` vs `PulseFlow.Application.*`). In a file that references both, use aliases:
  `using PulseFlowSender = PulseFlow.Application.Mediator.ISender;`.
- Each library only sees handlers implementing its own interfaces, so scanning the same assembly with both is safe.
- Migrate a feature completely (request, handler, behaviors it relies on, endpoint, tests) before moving to the next.
- When the last feature is migrated, remove `AddMediatR` and the MediatR package.

---

## Find & replace cheat sheet

Review each match, especially `IRequest<` (command or query?) and handler return statements.

| Find | Replace with |
|---|---|
| `using MediatR;` | `using PulseFlow.Application; using PulseFlow.Application.Commands; using PulseFlow.Application.Queries; using PulseFlow.Application.Mediator;` |
| `: IRequest<` | `: ICommand<` (writes) or `: IQuery<` (reads) |
| `: IRequest` (no generic) | `: ICommand` |
| `IRequestHandler<X, Y>` | `ICommandHandler<X, Y>` or `IQueryHandler<X, Y>` |
| `IRequestHandler<X>` | `ICommandHandler<X>` |
| `Task<Y> Handle(` | `ValueTask<Result<Y>> Handle(` |
| `Task Handle(` (request handlers) | `ValueTask<Result> Handle(` |
| `Task Handle(` (notification handlers) | `ValueTask Handle(` |
| `IStreamRequest<` / `IStreamRequestHandler<` | `IStreamQuery<` / `IStreamQueryHandler<` |
| `Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next` | `ValueTask<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next` |
| `await next(cancellationToken)` / `await next(ct)` | `await next()` |
| `Unit.Value` | `Result.Ok()` |
| `AddMediatR(cfg => ...)` | `AddMediator(assemblies)` + `Add...Behavior` calls (§1) |

After the replace: build, fix the handler return statements the compiler points at (`return Error...;` for failures),
and run your tests.

Questions or a case this guide does not cover? Open an issue at https://github.com/ffamaximus/PulseFlow/issues.
