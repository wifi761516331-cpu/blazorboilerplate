namespace BlazorBoilerplate.Core;

/// <summary>
/// 无返回值 Command 的显式结果类型。
/// <para>不用 <c>object?</c> 或 <c>null</c> 表示"无结果"，避免 Pipeline 泛型特化歧义。</para>
/// </summary>
public readonly struct Unit : IEquatable<Unit>
{
    /// <summary>唯一的 Unit 实例。</summary>
    public static readonly Unit Value = new();

    /// <inheritdoc />
    public bool Equals(Unit other) => true;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Unit;

    /// <inheritdoc />
    public override int GetHashCode() => 0;

    /// <inheritdoc />
    public override string ToString() => "()";

    public static bool operator ==(Unit left, Unit right) => true;

    public static bool operator !=(Unit left, Unit right) => false;
}
