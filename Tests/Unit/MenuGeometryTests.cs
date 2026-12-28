using System.Collections.Generic;
using System.Linq;
using ThronefallMP.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using Xunit;

namespace ThronefallMP.Tests;

// The mod's screens as the controller sees them: where each press leads, and that nothing is out of reach.
public class MenuGeometryTests
{
    private static readonly MoveDirection[] Directions =
        { MoveDirection.Left, MoveDirection.Right, MoveDirection.Up, MoveDirection.Down };

    private static (string name, Rect rect) Element(string name, float x, float y, float width, float height) =>
        (name, new Rect(x - width / 2, y - height / 2, width, height));

    // Eight weapons, the chosen one larger, and the button below them.
    private static readonly (string name, Rect rect)[] WeaponDialog = Enumerable.Range(0, 8)
        .Select(i => Element($"weapon{i}", -294 + 84 * i, 0, i == 3 ? 77 : 64, i == 3 ? 77 : 64))
        .Append(Element("confirm", 0, -144, 140, 48)).ToArray();

    private static readonly (string name, Rect rect)[] HostPanel =
    {
        Element("name", 80, 150, 400, 34), Element("password", 80, 105, 400, 34), Element("players", 80, 60, 400, 34),
        Element("friends", 80, 18, 400, 20), Element("cheats", 80, -20, 400, 20),
        Element("host", -60, -150, 100, 48), Element("back", 60, -150, 100, 48)
    };

    private static readonly (string name, Rect rect)[] PasswordDialog =
    {
        Element("field", 0, 20, 480, 34), Element("connect", -70, -70, 120, 48), Element("cancel", 70, -70, 120, 48)
    };

    private static (string name, Rect rect)[] LobbyList(int lobbies, bool recent, bool connect)
    {
        var elements = new List<(string, Rect)>();
        for (var i = 0; i < lobbies; ++i)
        {
            elements.Add(($"lobby{i}", new Rect(-900, -200 + (lobbies - i) * 100f, 1800, 50)));
        }

        if (recent)
        {
            elements.Add(Element("join", -540, -290, 280, 48));
        }

        elements.Add(Element("refresh", -800, -360, 160, 48));
        elements.Add(Element("friends", -630, -360, 180, 48));
        elements.Add(Element("password", -400, -360, 260, 48));
        elements.Add(Element("full", -180, -360, 150, 48));
        if (connect)
        {
            elements.Add(Element("connect", -450, -460, 300, 80));
        }

        elements.Add(Element("direct", -150, -460, 300, 80));
        elements.Add(Element("host", 150, -460, 300, 80));
        elements.Add(Element("back", 450, -460, 300, 80));
        return elements.ToArray();
    }

    private static (string name, Rect rect)[] Screen(string screen) => screen switch
    {
        "weapons" => WeaponDialog,
        "host" => HostPanel,
        "password" => PasswordDialog,
        "empty list" => LobbyList(0, false, false),
        "one lobby" => LobbyList(1, false, false),
        "one lobby chosen" => LobbyList(1, false, true),
        "three lobbies" => LobbyList(3, true, true),
        _ => LobbyList(20, true, false)
    };

    [Theory]
    [InlineData("weapons", "weapon3", "R", "weapon4")]
    [InlineData("weapons", "weapon0", "L", "weapon7")]
    [InlineData("weapons", "weapon7", "R", "weapon0")]
    [InlineData("weapons", "weapon6", "D", "confirm")]
    [InlineData("weapons", "weapon3", "U", "confirm")]
    [InlineData("host", "host", "U", "cheats")]
    [InlineData("host", "cheats", "UU", "players")]
    [InlineData("host", "host", "R", "back")]
    [InlineData("host", "back", "R", "host")]
    [InlineData("host", "back", "D", "name")]
    [InlineData("host", "name", "U", "back")]
    [InlineData("host", "name", "L", "name")]
    [InlineData("host", "name", "DDDDD", "back")]
    [InlineData("password", "field", "D", "connect")]
    [InlineData("password", "field", "DR", "cancel")]
    [InlineData("password", "cancel", "U", "field")]
    [InlineData("empty list", "host", "UU", "direct")]
    [InlineData("one lobby", "full", "U", "lobby0")]
    [InlineData("one lobby", "direct", "L", "back")]
    [InlineData("one lobby chosen", "direct", "L", "connect")]
    [InlineData("twenty lobbies", "host", "U", "full")]
    [InlineData("twenty lobbies", "host", "UU", "join")]
    [InlineData("twenty lobbies", "host", "UUU", "lobby19")]
    [InlineData("twenty lobbies", "lobby19", "U", "lobby18")]
    [InlineData("twenty lobbies", "lobby19", "D", "join")]
    [InlineData("twenty lobbies", "back", "D", "lobby0")]
    public void PressesLeadWhereTheyShould(string screen, string from, string presses, string to) =>
        Assert.Equal(to, Move(Screen(screen), from, presses, wrap: true));

    [Theory]
    [InlineData("weapons", "weapon7", "R")]
    [InlineData("twenty lobbies", "lobby0", "U")]
    public void AHeldDirectionStopsAtTheEnd(string screen, string from, string presses) =>
        Assert.Equal(from, Move(Screen(screen), from, presses, wrap: false));

    [Theory]
    [InlineData("weapons")]
    [InlineData("host")]
    [InlineData("password")]
    [InlineData("empty list")]
    [InlineData("one lobby")]
    [InlineData("three lobbies")]
    [InlineData("twenty lobbies")]
    public void EverythingCanBeReached(string screen)
    {
        var elements = Screen(screen);
        var rects = elements.Select(e => e.rect).ToList();
        foreach (var wrap in new[] { true, false })
        {
            var seen = new HashSet<int> { 0 };
            var open = new Queue<int>(seen);
            while (open.Count > 0)
            {
                var from = open.Dequeue();
                foreach (var next in Directions.Select(d => MenuGeometry.Next(rects, from, d, wrap)).Where(seen.Add))
                {
                    open.Enqueue(next);
                }
            }

            Assert.Empty(elements.Where((_, i) => !seen.Contains(i)).Select(e => e.name));
        }
    }

    [Fact]
    public void FindsTheNearestElement()
    {
        var rects = HostPanel.Select(e => e.rect).ToList();

        Assert.Equal("back", HostPanel[MenuGeometry.Nearest(rects, new Vector2(70, -130))].name);
        Assert.Equal(-1, MenuGeometry.Nearest(new List<Rect>(), Vector2.zero));
    }

    private static string Move((string name, Rect rect)[] elements, string from, string presses, bool wrap)
    {
        var rects = elements.Select(e => e.rect).ToList();
        var current = System.Array.FindIndex(elements, e => e.name == from);
        foreach (var press in presses)
        {
            var direction = press switch
            {
                'L' => MoveDirection.Left,
                'R' => MoveDirection.Right,
                'U' => MoveDirection.Up,
                _ => MoveDirection.Down
            };
            current = MenuGeometry.Next(rects, current, direction, wrap);
        }

        return elements[current].name;
    }
}
