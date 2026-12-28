using System;
using System.IO;
using ThronefallMP.Network;
using Xunit;

namespace ThronefallMP.Tests;

// The update takes the place of the DLL that is running. That one has to stay: a host gives it to friends who join.
public sealed class InstallTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mp-install").FullName;
    private readonly string _dll;
    private bool _installed;

    public InstallTests()
    {
        _dll = Path.Combine(_folder, "mod.dll");
        File.WriteAllText(_dll, "running");
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private void Install(string content) => ModUpdater.Replace(_dll, System.Text.Encoding.ASCII.GetBytes(content), ref _installed);

    [Fact]
    public void KeepsTheRunningOne()
    {
        Install("first");

        Assert.True(_installed);
        Assert.Equal("first", File.ReadAllText(_dll));
        Assert.Equal("running", File.ReadAllText(_dll + ".old"));
    }

    [Fact]
    public void AnotherUpdateBeforeTheRestartKeepsItToo()
    {
        Install("first");
        Install("second");

        Assert.Equal("second", File.ReadAllText(_dll));
        Assert.Equal("running", File.ReadAllText(_dll + ".old"));
    }

    [Fact]
    public void LeavesNothingElseBehind()
    {
        File.WriteAllText(_dll + ".old", "from the last update");

        Install("first");

        Assert.Equal("running", File.ReadAllText(_dll + ".old"));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }
}
