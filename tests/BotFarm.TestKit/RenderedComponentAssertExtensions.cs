using Bunit;
using Microsoft.AspNetCore.Components;
using NUnit.Framework.Internal;

namespace BotFarm.TestKit;

/// <summary>
/// Waits on rendered components with NUnit assertions.
/// </summary>
public static class RenderedComponentAssertExtensions
{
    /// <summary>
    /// Re-runs <paramref name="assertion"/> after each render until it passes or <paramref name="timeout"/> runs out.
    /// Use this, not bUnit's <c>WaitForAssertion</c>, with NUnit assertions.
    /// </summary>
    /// <remarks>
    /// NUnit records a failed assertion on the current test result before it throws, so with <c>WaitForAssertion</c> a
    /// check that fails before a later render would still fail the test after it passes.
    /// </remarks>
    public static void WaitForNUnitAssertion<TComponent>(
        this IRenderedComponent<TComponent> cut,
        Action assertion,
        TimeSpan? timeout = null)
        where TComponent : IComponent
    {
        cut.WaitForAssertion(
            () =>
            {
                using (new TestExecutionContext.IsolatedContext())
                {
                    assertion();
                }
            },
            timeout);
    }
}
