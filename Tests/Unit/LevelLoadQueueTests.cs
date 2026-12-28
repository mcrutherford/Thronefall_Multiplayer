using System;
using System.Collections.Generic;
using ThronefallMP.Network;
using ThronefallMP.Patches;
using Xunit;

namespace ThronefallMP.Tests;

// The host's level is up some seconds before the Deck's. What it sends in between has to wait, and must not be applied to
// a save that already contains it.
public sealed class LevelLoadQueueTests : IDisposable
{
    private readonly List<string> _applied = new();

    public LevelLoadQueueTests()
    {
        SceneTransitionManagerPatch.CurrentScene = "Nordfels";
        LevelLoadQueue.Forget();
        LevelLoadQueue.LevelLoading();
    }

    public void Dispose()
    {
        LevelLoadQueue.Forget();
        LevelLoadQueue.LevelReady();
    }

    private bool Receive(string message) => LevelLoadQueue.Defer(message, () => _applied.Add(message));

    [Fact]
    public void AppliesAtOnceWhenTheLevelIsReady()
    {
        LevelLoadQueue.LevelReady();

        Assert.False(Receive("castle"));
        Assert.True(LevelLoadQueue.Ready);
    }

    [Fact]
    public void KeepsTheOrderUntilTheLevelIsReady()
    {
        Assert.False(LevelLoadQueue.Ready);
        Assert.True(Receive("castle"));
        Assert.True(Receive("night"));
        Assert.Empty(_applied);

        LevelLoadQueue.LevelReady();
        LevelLoadQueue.LevelReady();

        Assert.Equal(new[] { "castle", "night" }, _applied);
    }

    [Fact]
    public void ANewerSaveContainsWhatCameBeforeIt()
    {
        Receive("castle");
        LevelLoadQueue.SaveArrived("Nordfels");
        Receive("house");

        LevelLoadQueue.SaveLoaded("Nordfels");
        LevelLoadQueue.LevelReady();

        Assert.Equal(new[] { "house" }, _applied);
    }

    [Fact]
    public void ASaveThatWasNotLoadedChangesNothing()
    {
        Receive("castle");
        LevelLoadQueue.SaveArrived("Nordfels");

        LevelLoadQueue.LevelReady();

        Assert.Equal(new[] { "castle" }, _applied);
    }

    [Fact]
    public void AFreshStartForgetsTheOldRun()
    {
        Receive("castle");
        LevelLoadQueue.Forget("Nordfels");
        Receive("tower");

        LevelLoadQueue.LevelReady();

        Assert.Equal(new[] { "tower" }, _applied);
    }

    [Fact]
    public void AMessageForAnotherLevelIsDropped()
    {
        Receive("castle");
        SceneTransitionManagerPatch.CurrentScene = "Frostsee";

        LevelLoadQueue.LevelReady();

        Assert.Empty(_applied);
    }

    [Fact]
    public void OneThatFailsDoesNotStopTheOthers()
    {
        LevelLoadQueue.Defer("broken", () => throw new InvalidOperationException());
        Receive("castle");

        LevelLoadQueue.LevelReady();

        Assert.Equal(new[] { "castle" }, _applied);
    }
}
