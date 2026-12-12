using AutoClicker.Application.Automation;
using AutoClicker.Core.Automation;
using AutoClicker.Infrastructure.Windows;

namespace AutoClicker.Infrastructure.Tests.Windows;

public sealed class HeldInputResilienceTests
{
    private sealed class StubScreenInfo : IScreenInfo
    {
        public ScreenBounds GetVirtualScreenBounds() => new(0, 0, 1920, 1080);
    }

    [Fact]
    public void Win32MouseInput_ReleaseAll_FailureMiddleAndMultiple_PreservesRetryAndExceptions()
    {
        var sentEvents = new List<uint>();
        var failButton = MouseButton.Middle;
        var mouse = new Win32MouseInput(new StubScreenInfo(), (flags, _, _) =>
        {
            sentEvents.Add(flags);
            if (failButton == MouseButton.Middle && (flags & 0x0040) != 0) // MouseEventMiddleUp
            {
                throw new InvalidOperationException("MiddleUp failed");
            }

            if (failButton == MouseButton.Left && (flags & 0x0004) != 0) // MouseEventLeftUp
            {
                throw new IOException("LeftUp failed");
            }
        });

        mouse.ButtonDown(MouseButton.Left);
        mouse.ButtonDown(MouseButton.Middle);
        mouse.ButtonDown(MouseButton.Right);
        Assert.True(mouse.HasHeldInputs);

        // Middle fails, but Left and Right must still be attempted and removed from held set
        var singleEx = Assert.Throws<InvalidOperationException>(() => mouse.ReleaseAll());
        Assert.Equal("MiddleUp failed", singleEx.Message);
        Assert.True(mouse.HasHeldInputs);
        Assert.Equal([MouseButton.Middle], mouse.GetHeldButtonsSnapshot());

        // Retry with no failure clears remaining held button
        failButton = (MouseButton)(-1);
        Assert.Equal(1, mouse.ReleaseAll());
        Assert.False(mouse.HasHeldInputs);
        Assert.Empty(mouse.GetHeldButtonsSnapshot());

        // Multiple failures surface AggregateException and keep both retryable
        mouse.ButtonDown(MouseButton.Left);
        mouse.ButtonDown(MouseButton.Middle);
        var mouse2 = new Win32MouseInput(new StubScreenInfo(), (flags, _, _) =>
        {
            if ((flags & (0x0004 | 0x0040)) != 0)
            {
                throw new InvalidOperationException($"Up failed: {flags}");
            }
        });
        mouse2.ButtonDown(MouseButton.Left);
        mouse2.ButtonDown(MouseButton.Middle);
        var agg = Assert.Throws<AggregateException>(() => mouse2.ReleaseAll());
        Assert.Equal(2, agg.InnerExceptions.Count);
        Assert.True(mouse2.HasHeldInputs);
    }

    [Fact]
    public async Task Win32KeyboardInput_ReleaseAll_FailureAndConcurrentCalls_PreservesHeldStateAndRecovers()
    {
        var failKey = 0x42; // 'B'
        var keyboard = new Win32KeyboardInput((vk, _, up) =>
        {
            if (up && vk == failKey)
            {
                throw new InvalidOperationException("KeyUp B failed");
            }
        });

        keyboard.KeyDown(0x41, false);
        keyboard.KeyDown(0x42, false);
        keyboard.KeyDown(0x43, true);
        Assert.True(keyboard.HasHeldInputs);

        // First call fails on 0x42, releases 0x41 and 0x43
        Assert.Throws<InvalidOperationException>(() => keyboard.ReleaseAll());
        Assert.True(keyboard.HasHeldInputs);
        Assert.Equal([(0x42, false)], keyboard.GetHeldKeysSnapshot());

        // Retry succeeds
        failKey = -1;
        Assert.Equal(1, keyboard.ReleaseAll());
        Assert.False(keyboard.HasHeldInputs);

        // Concurrent ReleaseAll calls do not corrupt held state
        for (var k = 0x41; k <= 0x4A; k++)
        {
            keyboard.KeyDown(k, false);
        }

        var tasks = Enumerable.Range(0, 6).Select(_ => Task.Run(() => keyboard.ReleaseAll())).ToArray();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(keyboard.HasHeldInputs);
        Assert.Empty(keyboard.GetHeldKeysSnapshot());
    }
}
