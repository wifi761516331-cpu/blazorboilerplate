using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace BlazorBoilerplate.Core.Benchmarks;

/// <summary>
/// BlazorBoilerplate.Core 轻量基准（不引入第三方基准框架依赖）：
/// 预热 2000 次 → 9 轮 × 20000 次迭代，取每轮均值的中位数。
/// 运行：dotnet run -c Release --project tests/BlazorBoilerplate.Core.Benchmarks
/// </summary>
public static class Program
{
    private const int Warmup = 2000;
    private const int Iterations = 20000;
    private const int Rounds = 9;

    public sealed record BenchCommand : ICommand;

    public sealed record BenchQuery(int Value) : IQuery<int>;

    public sealed record BenchEvent : INotification
    {
        public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
    }

    public sealed class BenchCommandHandler : ICommandHandler<BenchCommand>
    {
        public Task HandleAsync(BenchCommand command, CancellationToken ct = default) => Task.CompletedTask;
    }

    public sealed class BenchQueryHandler : IQueryHandler<BenchQuery, int>
    {
        public Task<int> HandleAsync(BenchQuery query, CancellationToken ct = default) => Task.FromResult(query.Value + 1);
    }

    public sealed class NoopHandler : ICommandHandler<NoopCommand>
    {
        public Task HandleAsync(NoopCommand command, CancellationToken ct = default) => Task.CompletedTask;
    }

    public sealed record NoopCommand : ICommand;

    public sealed class EventHandlers : INotificationHandler<BenchEvent>
    {
        public Task HandleAsync(BenchEvent notification, CancellationToken ct = default) => Task.CompletedTask;
    }

    public sealed class PassThroughBehavior<TRequest, TResult> : IPipelineBehavior<TRequest, TResult>
        where TRequest : IRequest<TResult>
    {
        public Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct) =>
            next(ct);
    }

    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine($"BlazorBoilerplate.Core 基准  ({Environment.OSVersion}, {Environment.Version}, Release)");
        Console.WriteLine($"预热 {Warmup:N0} 次 / 每场景 {Rounds} 轮 × {Iterations:N0} 次迭代，报告中位数均值\n");

        var results = new List<(string Scenario, double MicrosecondsPerOp)>();

        // 1) 直接调用 Handler（baseline）。
        var directHandler = new BenchQueryHandler();
        results.Add(("直接调用 Handler（baseline）", Measure(() => directHandler.HandleAsync(new BenchQuery(1)))));

        // 2) Dispatcher + 仅 Logging Behavior（默认 AddSmartCqrs()）。
        var minimal = BuildProvider();
        using (minimal)
        {
            var dispatcher = minimal.CreateScope().ServiceProvider.GetRequiredService<IDispatcher>();
            results.Add(("Dispatcher + Logging Behavior", Measure(() => dispatcher.QueryAsync<BenchQuery, int>(new BenchQuery(1)))));
        }

        // 3) Dispatcher + 6 个 Behavior（上下文/诊断/日志/重试/幂等/事务）。
        var full = BuildFullProvider();
        using (full)
        {
            var dispatcher = full.CreateScope().ServiceProvider.GetRequiredService<IDispatcher>();
            results.Add(("Dispatcher + 6 Behavior（完整管线）", Measure(() => dispatcher.QueryAsync<BenchQuery, int>(new BenchQuery(1)))));
            results.Add(("Dispatcher SendAsync 无返回值命令", Measure(() => dispatcher.SendAsync(new BenchCommand()))));
        }

        // 4) 多个 Notification Handler 顺序派发。
        var events = BuildEventProvider(5);
        using (events)
        {
            var dispatcher = events.CreateScope().ServiceProvider.GetRequiredService<IDispatcher>();
            results.Add(("Notification 顺序派发 ×5 Handler", Measure(() => dispatcher.PublishAsync(new BenchEvent()))));
        }

        // 5) DI 解析 Handler。
        var scope = BuildProvider();
        using (scope)
        {
            results.Add(("DI 解析 Query Handler", Measure(() => scope.CreateScope().ServiceProvider
                .GetRequiredService<IQueryHandler<BenchQuery, int>>()
                .HandleAsync(new BenchQuery(1)))));
        }

        Console.WriteLine($"{"场景",-44}{"µs/op",12}{"ns/op",12}");
        Console.WriteLine(new string('-', 68));
        foreach (var (name, us) in results)
            Console.WriteLine($"{name,-44}{us,12:F3}{us * 1000,12:F1}");
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(typeof(Program).Assembly);
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildFullProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options =>
        {
            options.UseRequestContext = true;
            options.UseDiagnostics = true;
            options.UseRetry = true;
            options.UseIdempotency = true;
            options.UseAuthorization = true;
            options.UseAuditing = true;
            options.UseTransactions = false; // 不注册 ITransactionManager 时自动直通
            options.HandlerAssemblies.Add(typeof(Program).Assembly);
        });
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildEventProvider(int handlerCount)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(typeof(Program).Assembly);
        for (var i = 0; i < handlerCount; i++)
            services.AddSingleton<INotificationHandler<BenchEvent>, EventHandlers>();
        return services.BuildServiceProvider();
    }

    private static double Measure(Func<Task> action)
    {
        var result = action();
        result.GetAwaiter().GetResult();

        for (var i = 0; i < Warmup; i++)
            action().GetAwaiter().GetResult();

        var roundAverages = new List<double>();
        for (var round = 0; round < Rounds; round++)
        {
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < Iterations; i++)
                action().GetAwaiter().GetResult();
            var elapsed = Stopwatch.GetElapsedTime(start);
            roundAverages.Add(elapsed.TotalMilliseconds * 1000 / Iterations); // µs/op
        }

        roundAverages.Sort();
        return roundAverages[roundAverages.Count / 2];
    }
}
