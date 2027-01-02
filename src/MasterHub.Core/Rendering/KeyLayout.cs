using System;
using System.Collections.Generic;

namespace MasterHub.Core.Rendering;

/// <summary>
/// Where the 15 keys lie on the 480 × 272 panel: the top left corner of every 72 × 72 key picture. This is the only place with these numbers;
/// wallpapers, the living deck, the pictures in the window and the virtual deck all ask here.
/// </summary>
public sealed class KeyLayout
{
    private readonly int[] _columns;
    private readonly int[] _rows;

    private KeyLayout(int[] columns, int[] rows) => (_columns, _rows) = (columns, rows);

    /// <summary>The positions the app uses: an even pitch of 102 × 100.</summary>
    public static KeyLayout Current { get; } = new([0, 102, 204, 306, 408], [0, 100, 200]);

    /// <summary>
    /// The key windows of another deck, measured with a camera. Only the position test shows them, next to <see cref="Current"/>: which of the
    /// two is right can be seen on a real deck only.
    /// </summary>
    public static KeyLayout Measured { get; } = new([5, 104, 203, 303, 402], [1, 101, 199]);

    public IReadOnlyList<int> Columns => _columns;

    public IReadOnlyList<int> Rows => _rows;

    /// <summary>The corner of a key (0–14, row by row) on the flat panel, or on the 272 × 480 picture of an upright deck.</summary>
    public (int X, int Y) Origin(int key, bool portrait = false)
    {
        int across = portrait ? _rows.Length : _columns.Length;
        int down = portrait ? _columns.Length : _rows.Length;
        int column = Math.Clamp(key % across, 0, across - 1);
        int row = Math.Clamp(key / across, 0, down - 1);
        return portrait ? (_rows[column], _columns[row]) : (_columns[column], _rows[row]);
    }
}
