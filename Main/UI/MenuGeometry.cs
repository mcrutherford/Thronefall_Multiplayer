using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ThronefallMP.UI;

// Finds the element a direction press leads to from the elements' rectangles alone (y points up), so a screen needs no
// hand-made links between its elements and nothing on it can be left unreachable.
public static class MenuGeometry
{
    // Returns the current index if there is nothing in that direction. With wrap it continues on the opposite side.
    public static int Next(IReadOnlyList<Rect> items, int current, MoveDirection direction, bool wrap)
    {
        return direction switch
        {
            MoveDirection.Left => NextInRow(items, current, -1, wrap),
            MoveDirection.Right => NextInRow(items, current, 1, wrap),
            MoveDirection.Up => NextRow(items, current, 1, wrap),
            MoveDirection.Down => NextRow(items, current, -1, wrap),
            _ => current
        };
    }

    public static int Nearest(IReadOnlyList<Rect> items, Vector2 position)
    {
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < items.Count; ++i)
        {
            var distance = (items[i].center - position).sqrMagnitude;
            if (distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static int NextInRow(IReadOnlyList<Rect> items, int current, int sign, bool wrap)
    {
        var from = items[current];
        var best = current;
        var bestDistance = float.MaxValue;
        var opposite = current;
        var oppositeDistance = 0f;
        for (var i = 0; i < items.Count; ++i)
        {
            if (i == current || !SameRow(from, items[i]))
            {
                continue;
            }

            var distance = sign * (items[i].center.x - from.center.x);
            if (distance > 0 && distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }

            if (distance < oppositeDistance)
            {
                opposite = i;
                oppositeDistance = distance;
            }
        }

        return best != current || !wrap ? best : opposite;
    }

    private static int NextRow(IReadOnlyList<Rect> items, int current, int sign, bool wrap)
    {
        var from = items[current];
        var row = -1;
        var rowDistance = float.MaxValue;
        var opposite = -1;
        var oppositeDistance = 0f;
        for (var i = 0; i < items.Count; ++i)
        {
            if (i == current || SameRow(from, items[i]))
            {
                continue;
            }

            var distance = sign * (items[i].center.y - from.center.y);
            if (distance > 0 && distance < rowDistance)
            {
                row = i;
                rowDistance = distance;
            }

            if (distance < oppositeDistance)
            {
                opposite = i;
                oppositeDistance = distance;
            }
        }

        if (row < 0)
        {
            if (!wrap || opposite < 0)
            {
                return current;
            }

            row = opposite;
        }

        // The closest one sideways in that row.
        var best = row;
        for (var i = 0; i < items.Count; ++i)
        {
            if (i != current && !SameRow(from, items[i]) && SameRow(items[row], items[i]) &&
                Math.Abs(items[i].center.x - from.center.x) < Math.Abs(items[best].center.x - from.center.x))
            {
                best = i;
            }
        }

        return best;
    }

    private static bool SameRow(Rect a, Rect b)
    {
        var overlap = Math.Min(a.yMax, b.yMax) - Math.Max(a.yMin, b.yMin);
        return overlap > 0.5f * Math.Min(a.height, b.height);
    }
}
