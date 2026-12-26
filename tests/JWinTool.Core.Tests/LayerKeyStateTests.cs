using JWinTool.Core.Features;

namespace JWinTool.Core.Tests;

/// <summary>
/// The layer key's own state machine, driven through <see cref="KeyboardRouter.Route"/>
/// so no system-wide hook is installed.
/// </summary>
public class LayerKeyStateTests
{
    /// <summary>
    /// A layer key that never reports its release. That is also what keeps these tests off
    /// the real keyboard state: with <c>ReportsKeyUp</c> false the recorded state is never
    /// reconciled against the physical CapsLock, which is up while the tests run.
    /// </summary>
    private static readonly RemapLayerKey SilentLayer = new(
        "test",
        VirtualKeys.CapsLock,
        ScanCode: 0,
        "TestLayer",
        HasNativeFunction: true,
        ReportsKeyUp: false);

    private const int A = 0x41;

    private sealed class Remap : IDisposable
    {
        private readonly RemapEnvironment _environment;

        private readonly List<int> _keyStateQueries = [];

        private bool _elevated;

        private bool _layerKeyHeld;

        private IntPtr _foregroundHandle = new(1);

        public KeyboardRouter Router { get; } = new();

        public List<RemapLayerKey> Taps { get; } = [];

        public ArrowKeyRemapController Controller { get; }

        /// <summary>Which keys the system's keyboard state was asked about, if any.</summary>
        public IReadOnlyList<int> KeyStateQueries => _keyStateQueries;

        /// <summary>Arrows sent as plain moves, in order.</summary>
        public List<int> ArrowsSent { get; } = [];

        /// <summary>Arrows sent as word-wise jumps, in order.</summary>
        public List<int> WordJumpsSent { get; } = [];

        public Remap(RemapLayerKey? layerKey = null)
        {
            _environment = new RemapEnvironment
            {
                IsElevatedForeground = () => _elevated,
                ForegroundHandle = () => _foregroundHandle,
                // Nothing is held on the machine running the tests, which is what a layer
                // key whose release never arrived looks like — and, for a vendor key, what
                // the system's state says even while it is held.
                IsKeyDown = virtualKey =>
                {
                    _keyStateQueries.Add(virtualKey);
                    return _layerKeyHeld;
                },
                // Recorded rather than sent: the real delivery types into whatever is
                // focused on the machine, which a test must not do.
                SendArrow = arrow =>
                {
                    ArrowsSent.Add(arrow);
                    return true;
                },
                PressControlAndSendArrow = arrow =>
                {
                    WordJumpsSent.Add(arrow);
                    return true;
                },
            };

            Controller = new ArrowKeyRemapController(
                Router,
                layerKey ?? SilentLayer,
                new ArrowKeyMappingOptions(),
                // Inline, so a tap has happened by the time the release returns.
                runOffHookThread: work => work(),
                synthesizeLayerTap: Taps.Add,
                environment: _environment);
        }

        public void FocusAnElevatedWindow() => _elevated = true;

        public void FocusAnotherWindow() => _foregroundHandle = new IntPtr(_foregroundHandle.ToInt64() + 1);

        /// <summary>Makes the keyboard agree that the layer key is being held down.</summary>
        public void HoldLayerKey() => _layerKeyHeld = true;

        public bool Route(int virtualKey, bool isKeyDown = true, bool injected = false, int scanCode = 0) =>
            Router.Route(new KeyboardHookEvent(
                virtualKey,
                IsKeyDown: isKeyDown,
                AltDown: false,
                Extended: false,
                Injected: injected,
                ScanCode: scanCode));

        public void Dispose() => Router.Dispose();
    }

    [Fact]
    public void TheRemapConsumesNothingWhileItIsOff()
    {
        using var remap = new Remap();

        Assert.False(remap.Route(VirtualKeys.CapsLock));
        Assert.False(remap.Route(VirtualKeys.I));
        Assert.False(remap.Route(A));
        Assert.False(remap.Route(VirtualKeys.CapsLock, isKeyDown: false));
        Assert.Empty(remap.Taps);
    }

    [Fact]
    public void TheLayerKeyIsSwallowedWhileTheRemapIsOn()
    {
        using var remap = new Remap();
        remap.Controller.EnableForTesting();

        // Swallowed in both directions: a press that reaches the application toggles the
        // caps state on the way to a chord.
        Assert.True(remap.Route(VirtualKeys.CapsLock));
        Assert.True(remap.Route(VirtualKeys.CapsLock, isKeyDown: false));
    }

    [Fact]
    public void AChordIsConsumedAndTheLettersReleaseWithIt()
    {
        using var remap = new Remap();
        remap.Controller.EnableForTesting();

        remap.Route(VirtualKeys.CapsLock);

        Assert.True(remap.Route(VirtualKeys.I));
        Assert.True(remap.Route(VirtualKeys.I, isKeyDown: false));
        Assert.Equal([VirtualKeys.Up], remap.ArrowsSent);
        Assert.Equal(1, remap.Controller.RemapCount);
    }

    [Fact]
    public void TheWordJumpChordsGoThroughTheControlHeldPath()
    {
        // N and M are the word-wise jumps, so they are the two that press Ctrl for real;
        // I/J/K/L are plain arrows. Sending all six the same way is what made a word jump
        // move one character, so the split is pinned here.
        using var remap = new Remap(RemapLayerKeys.Fn);
        remap.Controller.EnableForTesting();

        remap.Route(FnVirtualKey, scanCode: FnScanCode);

        foreach (var letterKey in (int[])[VirtualKeys.I, VirtualKeys.J, VirtualKeys.K, VirtualKeys.L, VirtualKeys.N, VirtualKeys.M])
        {
            Assert.True(remap.Route(letterKey));
        }

        Assert.Equal(
            [VirtualKeys.Up, VirtualKeys.Left, VirtualKeys.Down, VirtualKeys.Right],
            remap.ArrowsSent);
        Assert.Equal([VirtualKeys.Left, VirtualKeys.Right], remap.WordJumpsSent);
        Assert.Equal(6, remap.Controller.RemapCount);
    }

    [Fact]
    public void ATapThatArmedNothingIsGivenBackAsItself()
    {
        using var remap = new Remap(RemapLayerKeys.CapsLock);
        remap.Controller.EnableForTesting();
        remap.HoldLayerKey();

        remap.Route(VirtualKeys.CapsLock);
        remap.Route(VirtualKeys.CapsLock, isKeyDown: false);

        Assert.Equal([RemapLayerKeys.CapsLock], remap.Taps);
    }

    [Fact]
    public void ATapIsOnlyGivenBackForAKeyWhoseReleaseIsKnown()
    {
        // SilentLayer has a function of its own but never reports its release, and an Fn
        // key reports neither: neither can be replayed, because a tap that never ends is
        // not a tap.
        var silentButFunctioning = new RemapLayerKey("test", VirtualKeys.CapsLock, 0, "Silent", true, false);
        var reportingButPlain = new RemapLayerKey("test", VirtualKeys.CapsLock, 0, "Plain", false, true);

        foreach (var layerKey in (RemapLayerKey[])[silentButFunctioning, reportingButPlain])
        {
            using var remap = new Remap(layerKey);
            remap.Controller.EnableForTesting();

            remap.Route(VirtualKeys.CapsLock);
            remap.Route(VirtualKeys.CapsLock, isKeyDown: false);

            Assert.Empty(remap.Taps);
        }
    }

    [Fact]
    public void AKeyThatArmedAChordIsNotGivenBack()
    {
        using var remap = new Remap(RemapLayerKeys.CapsLock);
        remap.Controller.EnableForTesting();
        remap.HoldLayerKey();

        remap.Route(VirtualKeys.CapsLock);
        remap.Route(VirtualKeys.M);
        remap.Route(VirtualKeys.CapsLock, isKeyDown: false);

        Assert.Empty(remap.Taps);
    }

    [Fact]
    public void AutoRepeatDoesNotForgetTheChordThatWasUsed()
    {
        using var remap = new Remap(RemapLayerKeys.CapsLock);
        remap.Controller.EnableForTesting();
        remap.HoldLayerKey();

        remap.Route(VirtualKeys.CapsLock);
        remap.Route(VirtualKeys.CapsLock); // holding the key repeats the press
        remap.Route(VirtualKeys.L);
        remap.Route(VirtualKeys.CapsLock); // and keeps repeating while held
        remap.Route(VirtualKeys.CapsLock, isKeyDown: false);

        Assert.Empty(remap.Taps);
    }

    [Fact]
    public void ALayerThatNeverReportsItsReleaseArmsOneKeyOnly()
    {
        using var remap = new Remap();
        remap.Controller.EnableForTesting();

        remap.Route(VirtualKeys.CapsLock);
        // A key the remap does not know ends the hold: the firmware that sends a layer key
        // without a release is the same one that means "this one combination".
        remap.Route(A);

        Assert.False(remap.Route(VirtualKeys.I));
    }

    [Fact]
    public void EverythingElseIsLeftAloneUnderTheLayerKey()
    {
        using var remap = new Remap();
        remap.Controller.EnableForTesting();

        foreach (var virtualKey in (int[])[A, 0x09, 0x73, 0x20, 0x12, 0x11])
        {
            remap.Route(VirtualKeys.CapsLock);
            Assert.False(remap.Route(virtualKey));
        }
    }

    [Fact]
    public void ALetterWithoutTheLayerKeyIsLeftAlone()
    {
        using var remap = new Remap();
        remap.Controller.EnableForTesting();

        Assert.False(remap.Route(VirtualKeys.I));
        Assert.False(remap.Route(VirtualKeys.I, isKeyDown: false));
    }

    [Fact]
    public void AnInjectedLayerPressIsNotSwallowed()
    {
        using var remap = new Remap();
        remap.Controller.EnableForTesting();

        Assert.False(remap.Route(VirtualKeys.CapsLock, injected: true));
        // And it did not arm anything either.
        Assert.False(remap.Route(VirtualKeys.I));
    }

    [Fact]
    public void SwitchingOffForgetsTheLayer()
    {
        using var remap = new Remap();
        remap.Controller.EnableForTesting();
        remap.Route(VirtualKeys.CapsLock);

        remap.Controller.SetEnabled(false);
        Assert.False(remap.Route(VirtualKeys.I));

        remap.Controller.EnableForTesting();
        // The key is still physically down, but the remap is not the one that swallowed it.
        Assert.False(remap.Route(VirtualKeys.I));
    }

    [Fact]
    public void AnElevatedWindowKeepsItsCapsLock()
    {
        using var remap = new Remap(RemapLayerKeys.CapsLock);
        remap.Controller.EnableForTesting();
        remap.FocusAnElevatedWindow();

        // Nothing could be delivered to an elevated window, so swallowing a key that has a
        // function of its own there would only cost the user that function.
        Assert.False(remap.Route(VirtualKeys.CapsLock));
    }

    [Fact]
    public void AnElevatedWindowStillSwallowsFn()
    {
        using var remap = new Remap(RemapLayerKeys.Fn);
        remap.Controller.EnableForTesting();
        remap.HoldLayerKey();
        remap.FocusAnElevatedWindow();

        // Fn has no function of its own to protect, so it arms as usual; leaving it alone
        // would simply disable the remap in every administrator window without a word.
        Assert.True(remap.Route(FnVirtualKey, scanCode: FnScanCode));

        var warnings = 0;
        remap.Controller.RemapSkippedForElevatedWindow += () => warnings++;

        // The chord is recognised and handed through rather than deleted, and the user is
        // told why once.
        Assert.False(remap.Route(VirtualKeys.I));
        Assert.Equal(1, warnings);
        Assert.Equal(0, remap.Controller.RemapCount);
    }

    [Fact]
    public void AChordInAnElevatedWindowIsPassedThroughAndReportedOnce()
    {
        using var remap = new Remap(RemapLayerKeys.CapsLock);
        remap.Controller.EnableForTesting();
        remap.HoldLayerKey();

        var warnings = 0;
        remap.Controller.RemapSkippedForElevatedWindow += () => warnings++;

        // Armed before the focus moved to the elevated window, which is the only way a
        // chord can be recognised there.
        remap.Route(VirtualKeys.CapsLock);
        remap.FocusAnElevatedWindow();

        Assert.False(remap.Route(VirtualKeys.I));
        Assert.Equal(1, warnings);

        // The same window is not announced again, however much the user types in it.
        Assert.False(remap.Route(VirtualKeys.J));
        Assert.Equal(1, warnings);

        // A different one is.
        remap.FocusAnotherWindow();
        Assert.False(remap.Route(VirtualKeys.K));
        Assert.Equal(2, warnings);

        Assert.Empty(remap.Taps);
    }

    [Fact]
    public void ARecordedLayerTheKeyboardDisagreesWithDoesNotRemap()
    {
        // CapsLock does report its release, so a release that never arrives is caught by
        // asking the keyboard: ordinary typing must not turn into arrows.
        using var remap = new Remap(RemapLayerKeys.CapsLock);
        remap.Controller.EnableForTesting();

        remap.Route(VirtualKeys.CapsLock);

        Assert.False(remap.Route(VirtualKeys.I));
    }

    /// <summary>The Fn key as a keyboard that sends one reports it: vk=0xFF, scan=0x78.</summary>
    private const int FnVirtualKey = 0xFF;

    private const int FnScanCode = 0x78;

    [Fact]
    public void TheMeasuredFnKeyArmsEveryChordWhileItIsHeld()
    {
        using var remap = new Remap(RemapLayerKeys.Fn);
        remap.Controller.EnableForTesting();

        // The sequence the keyboard actually sends: Fn down, the six chords, Fn up.
        Assert.True(remap.Route(FnVirtualKey, scanCode: FnScanCode));

        foreach (var letterKey in (int[])[VirtualKeys.I, VirtualKeys.J, VirtualKeys.K, VirtualKeys.L, VirtualKeys.N, VirtualKeys.M])
        {
            Assert.True(remap.Route(letterKey, scanCode: 0x17));
        }

        Assert.True(remap.Route(FnVirtualKey, isKeyDown: false, scanCode: FnScanCode));
        Assert.Equal(6, remap.Controller.RemapCount);
        Assert.Equal(0, remap.Controller.InjectionFailureCount);

        // Nothing was replayed as a tap: Fn has no function of its own.
        Assert.Empty(remap.Taps);
    }

    [Fact]
    public void AFnChordIsNotUndoneByTheKeyboardState()
    {
        // The failure this pins: the layer armed on the Fn press and
        // was dropped again on the first chord letter, because the system's keyboard state
        // does not carry 0xFF and answered "not down" for a key that was being held. Every
        // letter leaked through and no chord was ever rewritten.
        using var remap = new Remap(RemapLayerKeys.Fn);
        remap.Controller.EnableForTesting();
        Assert.False(RemapLayerKeys.Fn.StateIsPollable);

        remap.Route(FnVirtualKey, scanCode: FnScanCode);
        Assert.True(remap.Route(VirtualKeys.I, scanCode: 0x17));

        // Asked about nothing: a vendor key's state comes from its own events.
        Assert.Empty(remap.KeyStateQueries);
    }

    [Fact]
    public void AKeyTheSystemDoesTrackIsStillReconciled()
    {
        using var remap = new Remap(RemapLayerKeys.CapsLock);
        remap.Controller.EnableForTesting();

        remap.Route(VirtualKeys.CapsLock);

        // CapsLock is in the system's keyboard state, so a release that never arrived is
        // caught by asking — which is what keeps a stuck layer from turning typing into
        // arrows.
        Assert.False(remap.Route(VirtualKeys.I));
        Assert.Equal([VirtualKeys.CapsLock], remap.KeyStateQueries);
    }

    [Fact]
    public void AnotherNamelessKeyIsNotTheFnKey()
    {
        using var remap = new Remap(RemapLayerKeys.Fn);
        remap.Controller.EnableForTesting();
        remap.HoldLayerKey();

        // 0xFF is where every key without a standard code lands, so the scan code is what
        // says which one it was.
        Assert.False(remap.Route(FnVirtualKey, scanCode: 0x63));

        // And it did not arm anything.
        Assert.False(remap.Route(VirtualKeys.I));
    }
}
