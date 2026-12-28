using System.Collections.Generic;
using ThronefallMP.Utils;
using UnityEngine;
using Xunit;

namespace ThronefallMP.Tests;

public class PathTests
{
    private static List<Vector3> Path(params float[] x) => new(System.Array.ConvertAll(x, v => new Vector3(v, 0f, 0f)));

    [Fact]
    public void TheSameOneIsNotSentAgain() => Assert.True(Helpers.SamePath(Path(0f, 1f, 2f), Path(0f, 1f, 2.01f)));

    [Fact]
    public void AnotherOneIs()
    {
        Assert.False(Helpers.SamePath(Path(0f, 1f, 2f), Path(0f, 1f, 2.1f)));
        Assert.False(Helpers.SamePath(Path(0f, 1f), Path(0f, 1f, 2f)));
    }
}
