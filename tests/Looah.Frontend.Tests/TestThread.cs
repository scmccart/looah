using System.Globalization;
using System.Runtime.ExceptionServices;

namespace Looah.Frontend.Tests;

/// <summary>
/// Runs work on a thread of its own, with a chosen stack size or culture, so the setting can't leak into other tests
/// (testing R7). An exception is rethrown on the calling thread rather than taking the test host down.
/// </summary>
internal static class TestThread
{
    public static T Run<T>(Func<T> work, int maxStackSize = 0, CultureInfo? culture = null)
    {
        T result = default!;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    if (culture is not null)
                    {
                        CultureInfo.CurrentCulture = culture;
                        CultureInfo.CurrentUICulture = culture;
                    }

                    result = work();
                }
                catch (Exception e)
                {
                    failure = ExceptionDispatchInfo.Capture(e);
                }
            },
            maxStackSize);
        thread.Start();
        thread.Join();
        failure?.Throw();
        return result;
    }
}
