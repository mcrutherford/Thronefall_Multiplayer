using System;
using ThronefallMP.Network;
using Xunit;

namespace ThronefallMP.Tests;

public sealed class LoadoutStateTests : IDisposable
{
    public void Dispose() => LoadoutState.Reset();

    // The saved run is only given up when somebody asked for a new one and nobody for the old one.
    [Theory]
    [InlineData(LoadoutState.RunChoice.New, LoadoutState.RunChoice.None, true)]
    [InlineData(LoadoutState.RunChoice.New, LoadoutState.RunChoice.New, true)]
    [InlineData(LoadoutState.RunChoice.New, LoadoutState.RunChoice.Continue, false)]
    [InlineData(LoadoutState.RunChoice.None, LoadoutState.RunChoice.None, false)]
    [InlineData(LoadoutState.RunChoice.Continue, LoadoutState.RunChoice.None, false)]
    public void ASavedRunIsNotLostByAccident(LoadoutState.RunChoice first, LoadoutState.RunChoice second, bool newRun)
    {
        LoadoutState.Ready[1] = first;
        LoadoutState.Ready[2] = second;

        Assert.Equal(newRun, LoadoutState.NewRunChosen);
    }

    [Fact]
    public void AnotherSessionStartsClean()
    {
        LoadoutState.Ready[1] = LoadoutState.RunChoice.New;
        LoadoutState.WeaponPicks[1] = Equipment.LongBow;
        LoadoutState.GridShown = LoadoutState.OpenedLocally = LoadoutState.OpenRefused = true;
        LoadoutState.RemoteOpenPending = LoadoutState.RemoteClosePending = LoadoutState.SuppressNextDiff = true;

        LoadoutState.Reset();

        Assert.Empty(LoadoutState.Ready);
        Assert.Empty(LoadoutState.WeaponPicks);
        Assert.False(LoadoutState.GridShown || LoadoutState.OpenedLocally || LoadoutState.OpenRefused ||
                     LoadoutState.RemoteOpenPending || LoadoutState.RemoteClosePending || LoadoutState.SuppressNextDiff);
    }
}
