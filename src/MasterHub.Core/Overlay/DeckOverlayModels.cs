using System.Collections.Generic;

namespace MasterHub.Core.Overlay;

/// <summary>What covers the dial, from the weakest to the strongest layer.</summary>
public enum OverlayKind
{
    /// <summary>A message that stays until it is cleared.</summary>
    Status = 0,
    /// <summary>A message shown for a few seconds.</summary>
    Notification = 1,
    /// <summary>The value a fader or knob just set (a ring, for a moment).</summary>
    Value = 2,
    /// <summary>A question on the dial, answered on the keys.</summary>
    Question = 3
}

/// <summary>The top layer: everything a renderer needs to draw it.</summary>
public sealed record OverlayContent(
    OverlayKind Kind,
    string Title,
    string Text,
    string? ColorHex = null,
    int? Percent = null,
    IReadOnlyList<string>? Answers = null,
    string? QuestionId = null);

public enum QuestionState
{
    Pending,
    Answered,
    Dismissed,
    TimedOut
}

/// <summary>A question and how it ended.</summary>
public sealed record DeckQuestion(string Id, QuestionState State, string? Answer = null, int? Index = null);

/// <summary>Where the answers of a question sit on the 5×3 key module: the bottom row, centred.</summary>
public static class QuestionLayout
{
    public const int MaxAnswers = 5;

    private static readonly int[][] Keys =
    {
        new[] { 12 },
        new[] { 11, 13 },
        new[] { 11, 12, 13 },
        new[] { 10, 11, 13, 14 },
        new[] { 10, 11, 12, 13, 14 }
    };

    /// <summary>Key index of each answer, in the order of the answers.</summary>
    public static IReadOnlyList<int> KeysFor(int answers) =>
        answers is >= 1 and <= MaxAnswers ? Keys[answers - 1] : System.Array.Empty<int>();
}
