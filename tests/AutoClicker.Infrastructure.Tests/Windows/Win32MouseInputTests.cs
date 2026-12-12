using System.Runtime.InteropServices;
using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;
using AutoClicker.Infrastructure.Windows;

namespace AutoClicker.Infrastructure.Tests.Windows;

/// <summary>Skipped unless AUTOCLICKER_ENABLE_REAL_INPUT_TESTS=1, because it drives the real mouse cursor.</summary>
public sealed class ManualFactAttribute : FactAttribute
{
    public const string EnableVariable = "AUTOCLICKER_ENABLE_REAL_INPUT_TESTS";

    public ManualFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(EnableVariable) != "1")
        {
            Skip = $"Manual test: sends real input. Set {EnableVariable}=1 to run it.";
        }
    }
}

public sealed class Win32MouseInputTests
{
    [Fact]
    public void InputStructure_MatchesTheNativeSize()
    {
        var expected = IntPtr.Size == 8 ? 40 : 28;

        Assert.Equal(expected, Marshal.SizeOf<NativeMethods.Input>());
    }

    [Theory]
    [InlineData(0, 1920)]
    [InlineData(-1920, 3840)]
    [InlineData(0, 2560)]
    [InlineData(-2560, 6400)]
    public void ToAbsolute_MapsBackToTheRequestedPixel(int left, int width)
    {
        var bounds = new ScreenBounds(left, 0, width, 1080);

        for (var offset = 0; offset < width; offset++)
        {
            var (dx, dy) = Win32MouseInput.ToAbsolute(new ScreenPoint(left + offset, 7), bounds);

            Assert.InRange(dx, 0, 65535);
            Assert.Equal(offset, (int)((long)dx * width / 65536));
            Assert.Equal(7, (int)((long)dy * 1080 / 65536));
        }
    }

    [Fact]
    public void ToAbsolute_ClampsPointsOutsideTheVirtualScreen()
    {
        var bounds = new ScreenBounds(0, 0, 1920, 1080);

        var (low, _) = Win32MouseInput.ToAbsolute(new ScreenPoint(-50, 0), bounds);
        var (high, _) = Win32MouseInput.ToAbsolute(new ScreenPoint(5000, 0), bounds);

        Assert.InRange(low, 0, 65535 / 1920);
        Assert.InRange(high, 65535 - (65535 / 1920), 65535);
    }

    [ManualFact]
    public void MoveTo_PlacesTheRealCursorOnTheRequestedPixels()
    {
        var screen = new Win32ScreenInfo();
        var input = new Win32MouseInput(screen);
        var bounds = screen.GetVirtualScreenBounds();
        var original = input.GetCursorPosition();
        try
        {
            ScreenPoint[] targets =
            [
                new(bounds.Left + 10, bounds.Top + 10),
                new(bounds.Left + (bounds.Width / 2), bounds.Top + (bounds.Height / 2)),
                new(bounds.Left + bounds.Width - 1, bounds.Top + bounds.Height - 1),
                new(bounds.Left + 777, bounds.Top + 333)
            ];

            foreach (var target in targets)
            {
                input.MoveTo(target);
                Assert.Equal(target, input.GetCursorPosition());
            }
        }
        finally
        {
            input.MoveTo(original);
        }
    }

    [Fact]
    public void ReleaseAll_AllSucceed_ReleasesEveryButtonAndClearsHeldState()
    {
        var screen = new StubScreenInfo();
        var attempts = new List<uint>();
        var input = new Win32MouseInput(screen, (flags, _, _) => attempts.Add(flags));

        input.ButtonDown(MouseButton.Left);
        input.ButtonDown(MouseButton.Right);
        input.ButtonDown(MouseButton.Middle);
        attempts.Clear();

        var released = input.ReleaseAll();

        Assert.Equal(3, released);
        Assert.Equal([NativeMethods.MouseEventLeftUp, NativeMethods.MouseEventRightUp, NativeMethods.MouseEventMiddleUp], attempts);
        Assert.Empty(input.GetHeldButtonsSnapshot());
    }

    [Fact]
    public void ReleaseAll_FirstReleaseFails_StillAttemptsRemainingButtonsAndTracksTruthfulHeldState()
    {
        var screen = new StubScreenInfo();
        var attempts = new List<uint>();
        var input = new Win32MouseInput(screen, (flags, _, _) =>
        {
            attempts.Add(flags);
            if (flags == NativeMethods.MouseEventLeftUp)
            {
                throw new MouseInputException("left-up blocked");
            }
        });

        input.ButtonDown(MouseButton.Left);
        input.ButtonDown(MouseButton.Right);
        input.ButtonDown(MouseButton.Middle);
        attempts.Clear();

        var ex = Assert.Throws<MouseInputException>(() => input.ReleaseAll());

        Assert.Equal("left-up blocked", ex.Message);
        Assert.Equal([NativeMethods.MouseEventLeftUp, NativeMethods.MouseEventRightUp, NativeMethods.MouseEventMiddleUp], attempts);
        Assert.Equal([MouseButton.Left], input.GetHeldButtonsSnapshot());
    }

    [Fact]
    public void ReleaseAll_MiddleReleaseFails_AttemptsBeforeAndAfterAndTracksTruthfulHeldState()
    {
        var screen = new StubScreenInfo();
        var attempts = new List<uint>();
        var input = new Win32MouseInput(screen, (flags, _, _) =>
        {
            attempts.Add(flags);
            if (flags == NativeMethods.MouseEventRightUp)
            {
                throw new MouseInputException("right-up blocked");
            }
        });

        input.ButtonDown(MouseButton.Left);
        input.ButtonDown(MouseButton.Right);
        input.ButtonDown(MouseButton.Middle);
        attempts.Clear();

        var ex = Assert.Throws<MouseInputException>(() => input.ReleaseAll());

        Assert.Equal("right-up blocked", ex.Message);
        Assert.Equal([NativeMethods.MouseEventLeftUp, NativeMethods.MouseEventRightUp, NativeMethods.MouseEventMiddleUp], attempts);
        Assert.Equal([MouseButton.Right], input.GetHeldButtonsSnapshot());
        Assert.True(input.HasHeldInputs);
    }

    [Fact]
    public void ReleaseAll_MultipleFailures_RetainsAllFailuresAndRetriesOnlyRemainingHeldButtons()
    {
        var screen = new StubScreenInfo();
        var attempts = new List<uint>();
        var failRemaining = true;
        var input = new Win32MouseInput(screen, (flags, _, _) =>
        {
            attempts.Add(flags);
            if (failRemaining && (flags == NativeMethods.MouseEventLeftUp || flags == NativeMethods.MouseEventMiddleUp))
            {
                throw new MouseInputException($"blocked:{flags}");
            }
        });

        input.ButtonDown(MouseButton.Left);
        input.ButtonDown(MouseButton.Right);
        input.ButtonDown(MouseButton.Middle);
        attempts.Clear();

        var agg = Assert.Throws<AggregateException>(() => input.ReleaseAll());

        Assert.Equal(2, agg.InnerExceptions.Count);
        Assert.Contains(agg.InnerExceptions, e => e.Message == $"blocked:{NativeMethods.MouseEventLeftUp}");
        Assert.Contains(agg.InnerExceptions, e => e.Message == $"blocked:{NativeMethods.MouseEventMiddleUp}");
        Assert.Equal([NativeMethods.MouseEventLeftUp, NativeMethods.MouseEventRightUp, NativeMethods.MouseEventMiddleUp], attempts);
        Assert.Equal([MouseButton.Left, MouseButton.Middle], input.GetHeldButtonsSnapshot());

        // Repeated ReleaseAll() attempts only the remaining failed buttons.
        attempts.Clear();
        failRemaining = false;
        var secondRelease = input.ReleaseAll();

        Assert.Equal(2, secondRelease);
        Assert.Equal([NativeMethods.MouseEventLeftUp, NativeMethods.MouseEventMiddleUp], attempts);
        Assert.Empty(input.GetHeldButtonsSnapshot());
    }

    private sealed class StubScreenInfo : IScreenInfo
    {
        public ScreenBounds GetVirtualScreenBounds() => new(0, 0, 1920, 1080);
        public ScreenBounds GetPrimaryScreenBounds() => new(0, 0, 1920, 1080);
    }
}
