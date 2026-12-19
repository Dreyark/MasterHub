using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using MasterHub.Core.Overlay;

namespace MasterHub.Core.Api;

/// <summary>The dial routes (T-19; on the keys of a deck without a dial): <c>/api/notify</c>, <c>POST /api/status</c>, <c>/api/ask</c>.</summary>
public sealed partial class LocalApiServer
{
    private const int MaxTitle = 24, MaxText = 120, MaxAnswer = 14;

    /// <summary>The layers on the dial (T-19). Without it the dial routes answer 503.</summary>
    public IDeckOverlayService? Overlay { get; set; }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex DialColor();

    private (int Status, object? Payload) PostNotify(string? body)
    {
        if (DialUnavailable(needsKeys: false) is { } unavailable) return unavailable;
        if (!TryRead<DialMessageRequest>(body, out var request, out var bad)) return bad;

        var errors = CheckMessage(request);
        int seconds = request.Seconds ?? 5;
        if (seconds is < 1 or > 60) errors.Add("seconds must be 1–60");
        if (errors.Count > 0) return Invalid(errors);

        Overlay!.Notify(request.Title?.Trim() ?? "", request.Text!.Trim(), request.Color, TimeSpan.FromSeconds(seconds));
        return (200, new { seconds });
    }

    private (int Status, object? Payload) PostDialStatus(string? body)
    {
        if (!TryRead<DialMessageRequest>(body, out var request, out var bad)) return bad;

        if (request.Clear)
        {
            if (Overlay == null) return (503, new { error = "the dial messages are not available" });
            Overlay.ClearStatus();   // also with the dial unplugged: nothing must come back when it returns
            return (200, new { status = "cleared" });
        }

        if (DialUnavailable(needsKeys: false) is { } unavailable) return unavailable;
        var errors = CheckMessage(request);
        if (errors.Count > 0) return Invalid(errors);

        Overlay!.SetStatus(request.Title?.Trim() ?? "", request.Text!.Trim(), request.Color);
        return (200, new { status = "shown" });
    }

    private (int Status, object? Payload) PostAsk(string? body)
    {
        if (DialUnavailable(needsKeys: true) is { } unavailable) return unavailable;
        if (!TryRead<AskRequest>(body, out var request, out var bad)) return bad;

        var errors = new List<string>();
        CheckText(errors, "question", request.Question, MaxText, required: true);
        CheckColor(errors, request.Color);
        var answers = (request.Answers ?? new()).Select(a => a?.Trim() ?? "").ToList();
        if (answers.Count is < 1 or > QuestionLayout.MaxAnswers) errors.Add($"answers: give 1–{QuestionLayout.MaxAnswers}");
        for (int i = 0; i < answers.Count; i++) CheckText(errors, $"answers[{i}]", answers[i], MaxAnswer, required: true);
        int timeout = request.TimeoutSeconds ?? 60;
        if (timeout is < 5 or > 600) errors.Add("timeoutSeconds must be 5–600");
        if (errors.Count > 0) return Invalid(errors);

        string? id = Overlay!.Ask(request.Question!.Trim(), answers, request.Color, TimeSpan.FromSeconds(timeout));
        return id == null
            ? (409, new { error = "another question is still open" })
            : (200, new AskResult(id, "pending"));
    }

    private (int Status, object? Payload) GetAsk(string id)
    {
        if (Overlay == null) return (503, new { error = "the dial messages are not available" });
        return Overlay.GetQuestion(id) is { } question
            ? (200, new AskResult(question.Id, question.State.ToString().ToLowerInvariant(), question.Answer, question.Index))
            : (404, new { error = "no such question" });
    }

    private (int Status, object? Payload)? DialUnavailable(bool needsKeys)
    {
        if (Overlay == null) return (503, new { error = "the dial messages are not available" });
        if (_hardware == null) return null;
        if (_hardware.IsStandby) return (409, new { error = "the deck is asleep" });
        if (needsKeys && !_hardware.IsKeypadConnected) return (409, new { error = "no keys are connected to answer on" });
        // without a dial the message goes on the top row of keys
        if (!_hardware.IsDialConnected && !_hardware.IsKeypadConnected) return (409, new { error = "no dial and no keys are connected to show it on" });
        return null;
    }

    private static List<string> CheckMessage(DialMessageRequest request)
    {
        var errors = new List<string>();
        CheckText(errors, "title", request.Title, MaxTitle, required: false);
        CheckText(errors, "text", request.Text, MaxText, required: true);
        CheckColor(errors, request.Color);
        return errors;
    }

    private static void CheckText(List<string> errors, string name, string? value, int max, bool required)
    {
        if (required && string.IsNullOrWhiteSpace(value)) errors.Add($"{name} is required");
        else if (value != null && value.Trim().Length > max) errors.Add($"{name} is longer than {max} characters");
    }

    private static void CheckColor(List<string> errors, string? color)
    {
        if (color != null && !DialColor().IsMatch(color)) errors.Add("color must be #rrggbb");
    }

    private static (int Status, object? Payload) Invalid(List<string> errors) =>
        (422, new { error = "validation failed – nothing was changed", errors });

    private static bool TryRead<T>(string? body, out T request, out (int Status, object? Payload) bad) where T : class, new()
    {
        bad = default;
        try
        {
            request = (body == null ? null : JsonSerializer.Deserialize<T>(body, ApiJson.Options)) ?? new T();
            return true;
        }
        catch (JsonException ex)
        {
            request = new T();
            bad = (400, new { error = "invalid JSON", detail = ex.Message });
            return false;
        }
    }
}
