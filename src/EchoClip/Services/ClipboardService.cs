using System.Runtime.InteropServices;
using EchoClip.Native;

namespace EchoClip.Services;

internal enum ClipboardReadStatus
{
    Text,
    NoText,
    Excluded,
    TooLarge,
    Busy,
}

internal readonly record struct ClipboardReadResult(ClipboardReadStatus Status, string? Text);

/// <summary>Plain-text-only clipboard access with retry, exclusions and own-write suppression.</summary>
internal sealed class ClipboardService
{
    private const int OpenAttempts = 12;
    private const int RetryDelayMilliseconds = 15;
    private readonly IntPtr _ownerWindow;
    private readonly uint _excludeFromMonitoringFormat;
    private readonly uint _canIncludeInHistoryFormat;
    private readonly uint _clipboardViewerIgnoreFormat;
    private int _ignoredSequenceNumber;

    public ClipboardService(IntPtr ownerWindow)
    {
        _ownerWindow = ownerWindow;
        _excludeFromMonitoringFormat = NativeMethods.RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
        _canIncludeInHistoryFormat = NativeMethods.RegisterClipboardFormatW("CanIncludeInClipboardHistory");
        _clipboardViewerIgnoreFormat = NativeMethods.RegisterClipboardFormatW("Clipboard Viewer Ignore");
    }

    /// <summary>Returns true when this notification was caused by our own paste/copy write.</summary>
    public bool ConsumeOwnWrite(uint sequenceNumber)
    {
        var ignored = Volatile.Read(ref _ignoredSequenceNumber);
        if (ignored == 0)
        {
            return false;
        }

        if (unchecked((uint)ignored) == sequenceNumber)
        {
            Interlocked.CompareExchange(ref _ignoredSequenceNumber, 0, ignored);
            return true;
        }

        // A different write won the race; the old suppression marker is stale.
        Interlocked.CompareExchange(ref _ignoredSequenceNumber, 0, ignored);
        return false;
    }

    public ClipboardReadResult ReadText(int maxCharacters)
    {
        for (var attempt = 0; attempt < OpenAttempts; attempt++)
        {
            if (!NativeMethods.OpenClipboard(IntPtr.Zero))
            {
                Thread.Sleep(RetryDelayMilliseconds);
                continue;
            }

            try
            {
                if (IsExcludedByOwner())
                {
                    return new ClipboardReadResult(ClipboardReadStatus.Excluded, null);
                }

                if (!NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT))
                {
                    return new ClipboardReadResult(ClipboardReadStatus.NoText, null);
                }

                var handle = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
                if (handle == IntPtr.Zero)
                {
                    return new ClipboardReadResult(ClipboardReadStatus.NoText, null);
                }

                var pointer = NativeMethods.GlobalLock(handle);
                if (pointer == IntPtr.Zero)
                {
                    return new ClipboardReadResult(ClipboardReadStatus.NoText, null);
                }

                try
                {
                    var totalBytes = NativeMethods.GlobalSize(handle).ToUInt64();
                    var totalCharacters = Math.Min(totalBytes / 2, (ulong)int.MaxValue);
                    if (totalCharacters == 0)
                    {
                        return new ClipboardReadResult(ClipboardReadStatus.NoText, null);
                    }

                    // Read only a bounded prefix. Never copy an unbounded clipboard allocation.
                    var prefixCharacters = (int)Math.Min(totalCharacters, (ulong)maxCharacters + 2UL);
                    var buffer = new char[prefixCharacters];
                    Marshal.Copy(pointer, buffer, 0, prefixCharacters);
                    var nullIndex = Array.IndexOf(buffer, '\0');
                    var length = nullIndex >= 0 ? nullIndex : prefixCharacters;
                    if (length > maxCharacters)
                    {
                        return new ClipboardReadResult(ClipboardReadStatus.TooLarge, null);
                    }

                    if (length == 0)
                    {
                        return new ClipboardReadResult(ClipboardReadStatus.NoText, null);
                    }

                    var text = new string(buffer, 0, length);
                    return string.IsNullOrWhiteSpace(text)
                        ? new ClipboardReadResult(ClipboardReadStatus.NoText, null)
                        : new ClipboardReadResult(ClipboardReadStatus.Text, text);
                }
                finally
                {
                    NativeMethods.GlobalUnlock(handle);
                }
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        }

        return new ClipboardReadResult(ClipboardReadStatus.Busy, null);
    }

    /// <summary>
    /// Replaces the clipboard with plain Unicode text. On success the chosen text becomes
    /// the system clipboard and the listener notification for this exact write is ignored.
    /// </summary>
    public bool WriteText(string text, out string? error)
    {
        for (var attempt = 0; attempt < OpenAttempts; attempt++)
        {
            if (!NativeMethods.OpenClipboard(_ownerWindow))
            {
                Thread.Sleep(RetryDelayMilliseconds);
                continue;
            }

            try
            {
                if (!NativeMethods.EmptyClipboard())
                {
                    error = "无法清空系统剪贴板。";
                    return false;
                }

                var characters = new char[text.Length + 1];
                text.CopyTo(0, characters, 0, text.Length);
                characters[text.Length] = '\0';
                var bytes = (UIntPtr)((ulong)characters.Length * sizeof(char));
                var handle = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE | NativeMethods.GMEM_ZEROINIT, bytes);
                if (handle == IntPtr.Zero)
                {
                    error = "无法为剪贴板内容分配内存。";
                    return false;
                }

                var pointer = NativeMethods.GlobalLock(handle);
                if (pointer == IntPtr.Zero)
                {
                    var code = Marshal.GetLastWin32Error();
                    NativeMethods.GlobalFree(handle);
                    error = $"无法写入剪贴板内存（错误 {code}）。";
                    return false;
                }

                try
                {
                    Marshal.Copy(characters, 0, pointer, characters.Length);
                }
                finally
                {
                    NativeMethods.GlobalUnlock(handle);
                }

                if (NativeMethods.SetClipboardData(NativeMethods.CF_UNICODETEXT, handle) == IntPtr.Zero)
                {
                    var code = Marshal.GetLastWin32Error();
                    NativeMethods.GlobalFree(handle);
                    error = $"无法把内容写入系统剪贴板（错误 {code}）。";
                    return false;
                }

                // Ownership of handle now belongs to the clipboard.
                Interlocked.Exchange(
                    ref _ignoredSequenceNumber,
                    unchecked((int)NativeMethods.GetClipboardSequenceNumber()));
                error = null;
                return true;
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        }

        error = "系统剪贴板暂时被其他程序占用，请稍后重试。";
        return false;
    }

    private bool IsExcludedByOwner()
    {
        if (_excludeFromMonitoringFormat != 0 &&
            NativeMethods.IsClipboardFormatAvailable(_excludeFromMonitoringFormat))
        {
            return true;
        }

        if (_clipboardViewerIgnoreFormat != 0 &&
            NativeMethods.IsClipboardFormatAvailable(_clipboardViewerIgnoreFormat))
        {
            return true;
        }

        if (_canIncludeInHistoryFormat == 0 ||
            !NativeMethods.IsClipboardFormatAvailable(_canIncludeInHistoryFormat))
        {
            return false;
        }

        var handle = NativeMethods.GetClipboardData(_canIncludeInHistoryFormat);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        var pointer = NativeMethods.GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var size = NativeMethods.GlobalSize(handle).ToUInt64();
            if (size >= sizeof(uint) && Marshal.ReadInt32(pointer) == 0)
            {
                return true;
            }
        }
        finally
        {
            NativeMethods.GlobalUnlock(handle);
        }

        return false;
    }
}
