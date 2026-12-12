using AutoClicker.Application.Automation;
using AutoClicker.Infrastructure.Windows;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoClicker.Infrastructure.Tests.Windows;

public sealed class Win32InputHookTests
{
    [Fact]
    public void Install_is_exclusive_and_uninstall_is_idempotent()
    {
        // No subscriber is attached, so nothing the user types or moves is read or stored.
        using var hook = new Win32InputHook(new SystemAutomationClock(), NullLogger<Win32InputHook>.Instance);

        hook.Install(mouse: true, keyboard: false);
        Assert.True(hook.IsInstalled);
        Assert.Throws<InvalidOperationException>(() => hook.Install(true, false));

        hook.Uninstall();
        hook.Uninstall();
        Assert.False(hook.IsInstalled);

        hook.Install(mouse: false, keyboard: true);
        hook.Dispose();
        Assert.False(hook.IsInstalled);
    }
}
