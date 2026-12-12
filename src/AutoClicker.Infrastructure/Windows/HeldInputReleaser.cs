using System.Runtime.ExceptionServices;

namespace AutoClicker.Infrastructure.Windows;

internal static class HeldInputReleaser
{
    internal static int ReleaseAll<T>(IEnumerable<T> pending, Action<T> release)
    {
        var released = 0;
        List<Exception>? failures = null;

        foreach (var item in pending)
        {
            try
            {
                release(item);
                released++;
            }
            catch (Exception ex)
            {
                failures ??= [];
                failures.Add(ex);
            }
        }

        if (failures is { Count: 1 })
        {
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }
        else if (failures is { Count: > 1 })
        {
            throw new AggregateException("One or more held inputs could not be released.", failures);
        }

        return released;
    }
}
