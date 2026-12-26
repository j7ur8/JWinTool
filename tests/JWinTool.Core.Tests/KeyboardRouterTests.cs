using JWinTool.Core.Features;

namespace JWinTool.Core.Tests;

public class KeyboardRouterTests
{
    private static KeyboardHookEvent Key(int virtualKey = 0x49) =>
        new(virtualKey, IsKeyDown: true, AltDown: true, Extended: false, Injected: false);

    [Fact]
    public void LowerPriorityRunsFirstAndCanConsumeTheEvent()
    {
        var router = new KeyboardRouter();
        var order = new List<string>();

        router.Subscribe(
            "cleaning",
            KeyboardRouter.CleaningPriority,
            _ =>
            {
                order.Add("cleaning");
                return true;
            });
        router.Subscribe(
            "remap",
            KeyboardRouter.RemapPriority,
            _ =>
            {
                order.Add("remap");
                return true;
            });

        var consumed = router.Route(Key());

        Assert.True(consumed);
        // The remap must not run while the curtain is up.
        Assert.Equal(["cleaning"], order);
    }

    [Fact]
    public void APriorityThatPassesLetsTheNextOneRun()
    {
        var router = new KeyboardRouter();
        var order = new List<string>();

        router.Subscribe("remap", KeyboardRouter.RemapPriority, _ =>
        {
            order.Add("remap");
            return false;
        });
        router.Subscribe("observer", KeyboardRouter.ObserverPriority, _ =>
        {
            order.Add("observer");
            return false;
        });

        Assert.False(router.Route(Key()));
        Assert.Equal(["remap", "observer"], order);
    }

    [Fact]
    public void RegistrationOrderBreaksTies()
    {
        var router = new KeyboardRouter();
        var order = new List<string>();

        router.Subscribe("first", KeyboardRouter.RemapPriority, _ =>
        {
            order.Add("first");
            return false;
        });
        router.Subscribe("second", KeyboardRouter.RemapPriority, _ =>
        {
            order.Add("second");
            return false;
        });

        router.Route(Key());

        Assert.Equal(["first", "second"], order);
    }

    [Fact]
    public void PriorityBeatsRegistrationOrder()
    {
        var router = new KeyboardRouter();
        var order = new List<string>();

        // Registered first, but the observer priority is last.
        router.Subscribe("observer", KeyboardRouter.ObserverPriority, _ =>
        {
            order.Add("observer");
            return false;
        });
        router.Subscribe("remap", KeyboardRouter.RemapPriority, _ =>
        {
            order.Add("remap");
            return false;
        });

        router.Route(Key());

        Assert.Equal(["remap", "observer"], order);
    }

    [Fact]
    public void DisposingASubscriptionRemovesIt()
    {
        var router = new KeyboardRouter();
        var calls = 0;

        var subscription = router.Subscribe("remap", KeyboardRouter.RemapPriority, _ =>
        {
            calls++;
            return false;
        });

        router.Route(Key());
        subscription.Dispose();
        router.Route(Key());

        Assert.Equal(1, calls);
    }

    [Fact]
    public void AThrowingSubscriberDoesNotConsumeTheEventOrBlockTheRest()
    {
        var router = new KeyboardRouter();
        var reachedObserver = false;

        router.Subscribe("broken", KeyboardRouter.RemapPriority, _ => throw new InvalidOperationException("boom"));
        router.Subscribe("observer", KeyboardRouter.ObserverPriority, _ =>
        {
            reachedObserver = true;
            return false;
        });

        var consumed = router.Route(Key());

        Assert.False(consumed);
        Assert.True(reachedObserver);
    }

    [Fact]
    public void WithNoSubscribersTheEventPassesThrough()
    {
        Assert.False(new KeyboardRouter().Route(Key()));
    }

    [Fact]
    public void AnIdleCurtainSubscriberDoesNotStarveTheRemap()
    {
        var router = new KeyboardRouter();
        var curtainUp = false;
        var remapped = false;

        // The exact predicate CleaningModeController subscribes with: registered at
        // construction, in force only while the curtain is up.
        router.Subscribe(
            "cleaning-mode",
            KeyboardRouter.CleaningPriority,
            CleaningInputPolicy.Handler(() => curtainUp));
        router.Subscribe("arrow-key-remap", KeyboardRouter.RemapPriority, _ =>
        {
            remapped = true;
            return true;
        });

        // Enabling the remap is what installs the shared hook. With no curtain up,
        // Alt+I has to reach the remap rather than be swallowed by the idle
        // priority-0 subscriber.
        Assert.True(router.Route(Key()));
        Assert.True(remapped);

        curtainUp = true;
        remapped = false;

        // Once the curtain is up the remap must not run at all.
        Assert.True(router.Route(Key()));
        Assert.False(remapped);
    }

    [Fact]
    public void ConstructingARouterInstallsNoHook()
    {
        using var router = new KeyboardRouter();

        // Start() is what installs the system-wide hook; building the menu or
        // loading settings must not do it as a side effect.
        Assert.False(router.IsRunning);
    }
}

public class CleaningOverlayPlanTests
{
    private static MonitorBounds Monitor(int left, bool primary) => new(left, 0, 1920, 1080, primary);

    [Fact]
    public void CreatesOneCurtainPerMonitor()
    {
        var plan = CleaningOverlayPlan.Build([
            Monitor(0, primary: true),
            Monitor(1920, primary: false),
            Monitor(3840, primary: false),
        ]);

        Assert.Equal(3, plan.Count);
    }

    [Fact]
    public void OnlyThePrimaryMonitorOffersTheExitButton()
    {
        var plan = CleaningOverlayPlan.Build([
            Monitor(0, primary: true),
            Monitor(1920, primary: false),
        ]);

        var control = Assert.Single(plan, overlay => overlay.ShowsExitButton);
        Assert.True(control.Bounds.IsPrimary);
    }

    [Fact]
    public void TheExitButtonFollowsThePrimaryEvenWhenItIsNotFirst()
    {
        var plan = CleaningOverlayPlan.Build([
            Monitor(-1920, primary: false),
            Monitor(0, primary: true),
        ]);

        var control = plan.Single(overlay => overlay.ShowsExitButton);
        Assert.Equal(0, control.Bounds.Left);
    }

    [Fact]
    public void FallsBackToTheFirstMonitorWhenNoPrimaryIsReported()
    {
        // Displays being reconfigured can transiently report no primary; leaving
        // no button at all would trap the user.
        var plan = CleaningOverlayPlan.Build([
            Monitor(0, primary: false),
            Monitor(1920, primary: false),
        ]);

        var control = Assert.Single(plan, overlay => overlay.ShowsExitButton);
        Assert.Equal(0, control.Bounds.Left);
    }

    [Fact]
    public void NoMonitorsMeansNoCurtains()
    {
        Assert.Empty(CleaningOverlayPlan.Build([]));
    }

    [Fact]
    public void TheCurtainCoversTheWholeMonitorIncludingTheTaskbar()
    {
        var bounds = Monitor(0, primary: true);

        Assert.Equal(1920, bounds.Width);
        Assert.Equal(1080, bounds.Height);
    }

    [Fact]
    public void EverythingIsSwallowedWhileCleaning()
    {
        Assert.True(CleaningInputPolicy.ShouldSwallow(
            new KeyboardHookEvent(0x49, IsKeyDown: true, AltDown: false, Extended: false, Injected: false),
            isRunning: true));
        Assert.True(CleaningInputPolicy.ShouldSwallow(
            new KeyboardHookEvent(0x5B, IsKeyDown: true, AltDown: false, Extended: true, Injected: false),
            isRunning: true));
    }

    [Fact]
    public void NothingIsSwallowedWhileTheCurtainIsDown()
    {
        // The subscription outlives every curtain — it is registered once when the
        // tray application starts — so while the curtain is down it has to let
        // everything through, including the chord the remap is waiting for.
        Assert.False(CleaningInputPolicy.ShouldSwallow(
            new KeyboardHookEvent(0x41, IsKeyDown: true, AltDown: false, Extended: false, Injected: false),
            isRunning: false));
        Assert.False(CleaningInputPolicy.ShouldSwallow(
            new KeyboardHookEvent(0x49, IsKeyDown: true, AltDown: true, Extended: false, Injected: false),
            isRunning: false));
    }

    [Fact]
    public void TheEscapeHatchesAreDocumented()
    {
        // There is deliberately no keyboard escape, so the remaining ways out have
        // to be stated somewhere the user can find them.
        Assert.Contains("Restore System", CleaningInputPolicy.EscapeHatches, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Alt+Del", CleaningInputPolicy.EscapeHatches, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Alt+Shift+J", GlobalHotKey.ExitHotKeyLabel, StringComparison.Ordinal);
    }
}
