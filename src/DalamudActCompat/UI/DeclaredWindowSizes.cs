using System.Numerics;
using Dalamud.Interface.Windowing;

namespace DalamudActCompat.UI;

/// <summary>
/// Dalamud multiplies the sizes a window declares (first size, smallest and largest size) by its
/// own interface scale only. This puts DACT's interface size on top of them. Windows that measure
/// their content instead follow the text size by themselves and declare nothing.
/// </summary>
internal sealed class DeclaredWindowSizes
{
    private readonly Dictionary<Window, Declared> declared = new(ReferenceEqualityComparer.Instance);

    /// <summary>Call before the windows are drawn, every frame, with the size on screen.</summary>
    public void Scale(IEnumerable<Window> windows, float scale)
    {
        foreach (var window in windows)
        {
            if (!declared.TryGetValue(window, out var entry))
            {
                // Until the player picks another size, nothing about a window is touched.
                if (scale == 1) continue;
                declared[window] = entry = new Declared();
            }

            // A window that has set a size since the last frame has declared anew (the ban notice
            // does when it is shown): what it holds is no longer what was put there.
            if (window.Size != entry.ShownSize) entry.Size = window.Size;
            var limits = window.SizeConstraints;
            if (limits?.MinimumSize != entry.ShownSmallest || limits?.MaximumSize != entry.ShownLargest)
            {
                (entry.Smallest, entry.Largest) = (limits?.MinimumSize, limits?.MaximumSize);
            }

            window.Size = entry.ShownSize = entry.Size * scale;
            entry.ShownSmallest = entry.Smallest * scale;
            // "No limit" is written as the largest number there is; it must stay a number.
            entry.ShownLargest = entry.Largest is { } largest ? Vector2.Min(largest * scale, new Vector2(float.MaxValue)) : null;
            if (limits is { } current && entry.ShownSmallest is { } least && entry.ShownLargest is { } most)
            {
                window.SizeConstraints = current with { MinimumSize = least, MaximumSize = most };
            }
        }
    }

    private sealed class Declared
    {
        public Vector2? Size, ShownSize;
        public Vector2? Smallest, Largest, ShownSmallest, ShownLargest;
    }
}
