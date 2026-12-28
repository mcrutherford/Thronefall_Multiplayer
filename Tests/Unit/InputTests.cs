using System.Linq;
using ThronefallMP.Components;
using Xunit;

namespace ThronefallMP.Tests;

// Copying and comparing the input is written by hand. One that is left out does not reach the other player.
public class InputTests
{
    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var field in typeof(PlayerNetworkData.Shared).GetFields().Where(f => !f.IsStatic))
        {
            data.Add(field.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void IsCopiedAndCompared(string name)
    {
        var field = typeof(PlayerNetworkData.Shared).GetField(name)!;
        PlayerNetworkData.Shared pressed = new(), known = new();
        field.SetValue(pressed, field.FieldType == typeof(bool) ? true : 0.5f);

        Assert.False(known.Compare(pressed));
        known.Set(pressed);
        Assert.True(known.Compare(pressed));
        Assert.Equal(field.GetValue(pressed), field.GetValue(known));
    }
}
