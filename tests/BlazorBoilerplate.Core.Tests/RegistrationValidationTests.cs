using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBoilerplate.Core.Tests;

/// <summary>架构成熟度：Handler 注册清单与启动校验。</summary>
public class RegistrationValidationTests
{
    // 注意：本类型会被“扫描当前测试程序集”的用例覆盖，其中故意保留一对重复 Handler
    // 与一个缺失 Handler 的定义，因此校验报告可能同时包含其它条目——断言一律使用 Contains。

    public sealed record OrphanCommand : ICommand; // 故意不写 Handler

    public sealed record DuplicateCommand : ICommand;

    public sealed class DuplicateHandlerA : ICommandHandler<DuplicateCommand>
    {
        public Task HandleAsync(DuplicateCommand command, CancellationToken ct = default) => Task.CompletedTask;
    }

    public sealed class DuplicateHandlerB : ICommandHandler<DuplicateCommand>
    {
        public Task HandleAsync(DuplicateCommand command, CancellationToken ct = default) => Task.CompletedTask;
    }

    public sealed record SoloQuery(int Id) : IQuery<string>;

    public sealed class SoloQueryHandler : IQueryHandler<SoloQuery, string>
    {
        public Task<string> HandleAsync(SoloQuery query, CancellationToken ct = default) => Task.FromResult("ok");
    }

    [Fact]
    public void Strict_MissingAndDuplicate_AreReported()
    {
        // OrphanCommand 无 Handler；DuplicateCommand 有两个实现；同一程序集扫描两次已去重。
        var services = new ServiceCollection();
        services.AddLogging();

        var ex = Assert.Throws<CqrsRegistrationException>(() =>
            services.AddSmartCqrs(options =>
            {
                options.HandlerAssemblies.Add(typeof(RegistrationValidationTests).Assembly);
                options.HandlerAssemblies.Add(typeof(RegistrationValidationTests).Assembly); // 重复扫描
                options.ValidateRegistrations = true;
                options.ValidationStrict = true;
            }));

        Assert.Contains(ex.Errors, e => e.Contains(typeof(OrphanCommand).FullName!));
        Assert.Contains(ex.Errors, e => e.Contains(typeof(DuplicateCommand).FullName!));
    }

    [Fact]
    public void Lenient_Missing_IsWarningWhileDuplicate_IsError()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(options =>
        {
            options.HandlerAssemblies.Add(typeof(RegistrationValidationTests).Assembly);
            options.ValidateRegistrations = true; // 宽松
        });

        var report = services.ValidateSmartCqrsRegistrations();
        Assert.DoesNotContain(report.Errors, e => e.Contains(typeof(OrphanCommand).FullName!));
        Assert.Contains(report.Warnings, w => w.Contains(typeof(OrphanCommand).FullName!));
        Assert.Contains(report.Errors, e => e.Contains(typeof(DuplicateCommand).FullName!));
    }

    [Fact]
    public void RepeatedAssemblyScan_RegistersEachHandlerOnce()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(typeof(RegistrationValidationTests).Assembly, typeof(RegistrationValidationTests).Assembly);

        // SoloQueryHandler 在两次扫描中只保留一个注册。
        var descriptors = services.Where(d => d.ServiceType == typeof(IQueryHandler<SoloQuery, string>)).ToList();
        var handler = Assert.Single(descriptors);
        Assert.Equal(typeof(SoloQueryHandler), handler.ImplementationType);
    }

    [Fact]
    public void ExplicitRegistration_AfterScan_IsDetectedAsDuplicate()
    {
        // 扫描后手动 AddTransient 同一接口会产生第二个注册——启动校验必须能抓到。
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(typeof(RegistrationValidationTests).Assembly);
        services.AddTransient<IQueryHandler<SoloQuery, string>, SoloQueryHandler>();

        var report = services.ValidateSmartCqrsRegistrations();
        Assert.Contains(report.Errors, e => e.Contains(typeof(SoloQuery).FullName!));
    }

    [Fact]
    public void Catalog_RecordsScannedMetadata()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCqrs(typeof(RegistrationValidationTests).Assembly);

        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<SmartCqrsRegistrationCatalog>();

        Assert.Contains(typeof(RegistrationValidationTests).Assembly, catalog.ScannedAssemblies);
        Assert.Contains(catalog.Registrations, r => r.ImplType == typeof(SoloQueryHandler));
    }
}
