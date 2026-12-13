namespace Sample.Hello.Application;

/// <summary>示例模块问候服务契约（Application 层依赖倒置）。</summary>
public interface IGreetingService
{
    string Greet(string name);
}
