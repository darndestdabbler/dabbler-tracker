using System.Runtime.CompilerServices;
using Bunit;

namespace Dabbler.Tracker.Tests;

/// <summary>
/// How long bUnit waits for what a page shows later. Its own second is too
/// short while the whole suite runs at once; a wait still ends as soon as it is met.
/// </summary>
internal static class WaitTimeout
{
    [ModuleInitializer]
    internal static void Set() => BunitContext.DefaultWaitTimeout = TimeSpan.FromSeconds(15);
}
