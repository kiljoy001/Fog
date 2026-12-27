using System.Reflection;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>An interface answered by one function, for the few calls a test looks at.</summary>
public class Fake : DispatchProxy
{
    private Func<MethodInfo, object?[], object?> answer = (method, _) => throw new NotSupportedException(method.Name);

    /// <summary>Makes a T whose every call goes to the function.</summary>
    public static T Of<T>(Func<MethodInfo, object?[], object?> answer)
        where T : class
    {
        T made = Create<T, Fake>();
        ((Fake)(object)made).answer = answer;
        return made;
    }

    /// <inheritdoc/>
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => answer(targetMethod!, args ?? []);
}
