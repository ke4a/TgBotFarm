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
    /// How long a wait lasts when no timeout is given.
    /// </summary>
    /// <remarks>
    /// bUnit's one-second default is too short on busy CI runners, where background work such as loading chat names
    /// can take longer to finish. A passing wait still returns at once.
    /// </remarks>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Re-runs <paramref name="assertion"/> after each render until it passes or <paramref name="timeout"/>, by default
    /// <see cref="DefaultTimeout"/>, runs out.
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
            timeout ?? DefaultTimeout);
    }
}
