# BlazorBoilerplate.Cqrs 基准测试结果

- 日期：2026-12-11
- 机器：Windows NT 10.0.22631（.NET 10.0.15，Release 构建）
- 方法：预热 2,000 次 → 9 轮 × 20,000 次迭代，报告中位数均值
- 运行命令：

```bash
dotnet run -c Release --project tests/BlazorBoilerplate.Cqrs.Benchmarks
```

## 结果

| 场景 | µs/op |
| --- | ---: |
| 直接调用 Handler（baseline） | 0.017 |
| DI 解析 Query Handler | 0.106 |
| Dispatcher + Logging Behavior（默认注册） | 2.294 |
| Dispatcher SendAsync 无返回值命令 | 2.362 |
| Notification 顺序派发 ×5 Handler | 0.529 |
| Dispatcher + 6 Behavior（完整管线） | 4.356 |

## 结论

- Dispatcher 相对直接调用 Handler 的开销约 2.3 µs/op，主要来自异步状态机、DI Scope 解析与委托链构建；每增加一个 Behavior 约 0.3–0.4 µs。
- 域事件派发元数据（MakeGenericType + GetMethod）已按事件类型缓存（`Dispatcher.EventMetadata`），高频派发路径不再重复反射查找。
- Pipeline 构建仅物化 Behavior 数组并构建委托闭包，**不缓存任何 Scoped 实例**；缓存只包含类型元数据。
- 依据"先测量、再优化"原则：以上开销在业务 Handler 的 I/O 成本面前可忽略，暂不做进一步微优化（例如 source-generated pipeline），避免显著增加复杂度。
