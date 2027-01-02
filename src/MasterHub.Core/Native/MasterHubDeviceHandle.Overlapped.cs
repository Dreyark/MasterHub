using System;

namespace MasterHub.Core.Native;

public sealed partial class MasterHubDeviceHandle
{
    private volatile bool _overlapPictures;

    /// <summary>Whether the parts of a picture are sent several at a time (P-07) instead of each one waiting for the one before.</summary>
    public bool OverlapPictures
    {
        get => _overlapPictures;
        set => _overlapPictures = value;
    }

    /// <summary>
    /// One picture with several parts on their way at once. No other report gets in between: both locks are held until the last part has
    /// arrived, so a hand-back waits for it too.
    /// </summary>
    private int SendPictureOverlapped(byte opcode, byte tag, byte[] jpeg, int total)
    {
        byte[] report = ReportBuilders.NewPictureReport(opcode, tag);
        if (IsForbiddenReport(report)) return -1;

        lock (_pictureLock)
        lock (_writeLock)
        {
            if (_state.IsReleased) return ResultReleased;
            if (!IsValid) return 7;

            bool held = false;
            try
            {
                _handle.DangerousAddRef(ref held);   // closing the module meanwhile only marks the handle: it stays ours until the end
                using var writes = new OverlappedWrites(_handle.DangerousGetHandle(), report.Length,
                    (total + ReportBuilders.PictureChunkMax - 1) / ReportBuilders.PictureChunkMax);
                return SendParts(writes, report, jpeg, total);
            }
            catch (ObjectDisposedException)
            {
                return 7;
            }
            finally
            {
                if (held) _handle.DangerousRelease();
            }
        }
    }

    private int SendParts(OverlappedWrites writes, byte[] report, byte[] jpeg, int total)
    {
        ushort index = 0;
        for (int sent = 0; sent < total; index++)
        {
            if (!IsValid) return 7;
            if (_state.IsReleased)
            {
                writes.Finish();   // what is on its way arrives before the hand-back
                return ResultReleased;
            }

            int length = Math.Min(total - sent, ReportBuilders.PictureChunkMax);
            ReportBuilders.FillPictureChunk(report, index, jpeg, sent, length, isLast: sent + length == total);
            if (writes.Write(report) is not 0 and var failed) return Explain(failed);
            sent += length;
        }
        return Explain(writes.Finish());
    }

    /// <summary>The same codes as for a single report: 2 = timed out; a module that is gone is remembered as gone.</summary>
    private int Explain(int result)
    {
        if (result == OverlappedWrites.TimedOut) return 2;
        if (result is (int)ERROR_DEVICE_NOT_CONNECTED or 6 or 2) _isDisconnected = true;
        return result;
    }
}
