using AutoClicker.Application.Automation;
using AutoClicker.Infrastructure.Windows;

namespace AutoClicker.Infrastructure.Tests.Windows;

public sealed class Win32KeyboardInputTests
{
    [Fact]
    public void ReleaseAll_AllSucceed_ReleasesEveryKeyAndClearsHeldState()
    {
        var attempts = new List<(int Key, bool Extended)>();
        var input = new Win32KeyboardInput((vk, ext, up) =>
        {
            if (up)
            {
                attempts.Add((vk, ext));
            }
        });

        input.KeyDown(0x41, false);
        input.KeyDown(0x26, true);
        input.KeyDown(0x42, false);

        var released = input.ReleaseAll();

        Assert.Equal(3, released);
        Assert.Equal([(0x41, false), (0x26, true), (0x42, false)], attempts);
        Assert.Empty(input.GetHeldKeysSnapshot());
    }

    [Fact]
    public void ReleaseAll_FirstReleaseFails_StillAttemptsRemainingKeysAndTracksTruthfulHeldState()
    {
        var attempts = new List<(int Key, bool Extended)>();
        var input = new Win32KeyboardInput((vk, ext, up) =>
        {
            if (!up)
            {
                return;
            }

            attempts.Add((vk, ext));
            if (vk == 0x41)
            {
                throw new MouseInputException("key-A blocked");
            }
        });

        input.KeyDown(0x41, false);
        input.KeyDown(0x26, true);
        input.KeyDown(0x42, false);

        var ex = Assert.Throws<MouseInputException>(() => input.ReleaseAll());

        Assert.Equal("key-A blocked", ex.Message);
        Assert.Equal([(0x41, false), (0x26, true), (0x42, false)], attempts);
        Assert.Equal([(0x41, false)], input.GetHeldKeysSnapshot());
    }

    [Fact]
    public void ReleaseAll_MiddleReleaseFails_AttemptsBeforeAndAfterAndTracksTruthfulHeldState()
    {
        var attempts = new List<(int Key, bool Extended)>();
        var input = new Win32KeyboardInput((vk, ext, up) =>
        {
            if (!up)
            {
                return;
            }

            attempts.Add((vk, ext));
            if (vk == 0x26)
            {
                throw new MouseInputException("key-Up blocked");
            }
        });

        input.KeyDown(0x41, false);
        input.KeyDown(0x26, true);
        input.KeyDown(0x42, false);

        var ex = Assert.Throws<MouseInputException>(() => input.ReleaseAll());

        Assert.Equal("key-Up blocked", ex.Message);
        Assert.Equal([(0x41, false), (0x26, true), (0x42, false)], attempts);
        Assert.Equal([(0x26, true)], input.GetHeldKeysSnapshot());
        Assert.True(input.HasHeldInputs);
    }

    [Fact]
    public void ReleaseAll_MultipleFailures_RetainsAllFailuresAndRetriesOnlyRemainingHeldKeys()
    {
        var attempts = new List<(int Key, bool Extended)>();
        var failRemaining = true;
        var input = new Win32KeyboardInput((vk, ext, up) =>
        {
            if (!up)
            {
                return;
            }

            attempts.Add((vk, ext));
            if (failRemaining && (vk == 0x41 || vk == 0x42))
            {
                throw new MouseInputException($"blocked:{vk}");
            }
        });

        input.KeyDown(0x41, false);
        input.KeyDown(0x26, true);
        input.KeyDown(0x42, false);

        var agg = Assert.Throws<AggregateException>(() => input.ReleaseAll());

        Assert.Equal(2, agg.InnerExceptions.Count);
        Assert.Contains(agg.InnerExceptions, e => e.Message == $"blocked:{0x41}");
        Assert.Contains(agg.InnerExceptions, e => e.Message == $"blocked:{0x42}");
        Assert.Equal([(0x41, false), (0x26, true), (0x42, false)], attempts);
        Assert.Equal([(0x41, false), (0x42, false)], input.GetHeldKeysSnapshot());

        // Repeated ReleaseAll() attempts only the remaining failed keys.
        attempts.Clear();
        failRemaining = false;
        var secondRelease = input.ReleaseAll();

        Assert.Equal(2, secondRelease);
        Assert.Equal([(0x41, false), (0x42, false)], attempts);
        Assert.Empty(input.GetHeldKeysSnapshot());
    }
}
