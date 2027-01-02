using System;
using System.Threading.Tasks;
using MasterHub.Core.Actions;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Reports whether a key's action worked (T-07): integrations return a task; its outcome marks or clears the red corner.</summary>
public partial class CanvasViewModel
{
    /// <summary>
    /// Watches an integration call that was started for <paramref name="key"/>. A <c>false</c> result or an exception marks the
    /// key as failed (red corner, reason logged); a success clears the mark. An <see cref="ActionResult"/> or <see cref="IActionAnswer"/> is shown as it is; other result types count as success.
    /// </summary>
    /// <param name="refused">What to tell the user when the answer is <c>false</c>.</param>
    private void Track<T>(KeyItemViewModel key, Task<T> task, string? refused = null)
    {
        int view = _pageRenderVersion;
        _ = task.ContinueWith(t =>
        {
            ActionResult result;
            if (t.IsFaulted) result = ActionResult.Failed(t.Exception?.GetBaseException().Message ?? "failed");
            else if (t.IsCanceled) return;
            else if (t.Result is bool ok) result = ActionResult.FromBool(ok, refused ?? ServiceText.Of("ServiceRefused"));
            else if (t.Result is ActionResult answer) result = answer;   // it says itself what went wrong
            else if (t.Result is IActionAnswer { Success: false } no) result = ActionResult.Failed(string.IsNullOrWhiteSpace(no.ErrorMessage) ? refused ?? ServiceText.Of("ServiceRefused") : no.ErrorMessage);
            else result = ActionResult.Ok;

            ReportActionResult(key, result, view);
        }, TaskScheduler.Default);
    }

    private void Track(KeyItemViewModel key, Task task)
    {
        int view = _pageRenderVersion;
        _ = task.ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            ReportActionResult(key, t.IsFaulted
                ? ActionResult.Failed(t.Exception?.GetBaseException().Message ?? "failed")
                : ActionResult.Ok, view);
        }, TaskScheduler.Default);
    }

    /// <summary>Shows a key on or off once a service has answered, unless another page came up meanwhile: another key is in that place then.</summary>
    /// <param name="view"><see cref="_pageRenderVersion"/> at the time of the press.</param>
    private void ShowAnswer(KeyItemViewModel key, int view, bool on) => global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (view != _pageRenderVersion) return;
        key.IsActiveToggleState = on;
        RenderKeyVisual(key, sendToHardware: true);
    });

    /// <param name="view"><see cref="_pageRenderVersion"/> at the time of the press, for a result that comes later.</param>
    internal void ReportActionResult(KeyItemViewModel key, ActionResult result, int? view = null)
    {
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (view != null && view != _pageRenderVersion)
            {
                PostFailureNotice(key, result);   // the press failed all the same, but the key that is there now did nothing wrong
                return;
            }
            if (!key.ApplyActionResult(result)) return;

            if (result.IsFailure)
            {
                System.Diagnostics.Debug.WriteLine($"[key {key.Index + 1}] {key.AssignedAction} failed: {result.Reason}");
                PostFailureNotice(key, result);   // T-34 #8: a banner in the window, not only a log line
            }
            RenderKeyVisual(key, sendToHardware: true);
        });
    }
}
