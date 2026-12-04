// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Devices.Enumeration;
using Windows.Devices.HumanInterfaceDevice;
using Windows.Win32;
using Windows.Win32.Devices.HumanInterfaceDevice;
using Windows.Win32.Foundation;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record PeripheralBatteryScan(IReadOnlyList<PeripheralBatteryReading> Readings, string? Message);

internal static partial class LogitechReceiver
{
    private const ushort VendorId = 0x046D;
    private const ushort ProductId = 0xC52B;
    private const ushort UsagePage = 0xFF00;
    private const ushort ShortUsage = 1;
    private const ushort LongUsage = 2;
    private const int HidpSuccess = 0x00110000;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const uint OpenOverlapped = 0x40000000;
    private const string InstanceIdProperty = "System.Devices.DeviceInstanceId";
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromMilliseconds(400);

    internal static async Task<PeripheralBatteryScan> ReadAsync(CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(ScanTimeout);
        var readings = new List<PeripheralBatteryReading>();
        try
        {
            var shortCollections = await FindCollectionsAsync(ShortUsage, deadline.Token).ConfigureAwait(false);
            var longCollections = await FindCollectionsAsync(LongUsage, deadline.Token).ConfigureAwait(false);
            if (shortCollections.Count == 0 && longCollections.Count == 0)
            {
                return new([], "Connect a supported Logitech Unifying receiver (C52B).");
            }

            var opened = false;
            foreach (var group in shortCollections)
            {
                deadline.Token.ThrowIfCancellationRequested();
                var shortPaths = group.Take(2).ToArray();
                var longPaths = longCollections[group.Key].Take(2).ToArray();
                if (shortPaths.Length != 1 || longPaths.Length != 1)
                {
                    continue;
                }

                try
                {
                    using var longReports = OpenReports(longPaths[0], LongUsage, LogitechBattery.LongReportLength, FileAccess.Read);
                    if (longReports is null)
                    {
                        continue;
                    }

                    using var shortReports = OpenReports(
                        shortPaths[0], ShortUsage, LogitechBattery.ShortReportLength, FileAccess.ReadWrite);
                    if (shortReports is null)
                    {
                        continue;
                    }

                    opened = true;
                    var battery = new LogitechBattery((request, token) => ExchangeAsync(shortReports, longReports, request, token));
                    await battery.ReadAsync(readings, deadline.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A busy or unplugged receiver must not block other receivers.
                }
            }

            var message = readings.Count > 0 ? null :
                opened ? "No battery readings available. Wake a paired device and check again." :
                "Windows could not open a supported Unifying receiver.";
            return new(readings, message);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return new(readings, "The battery check timed out.");
        }
    }

    private static async Task<ILookup<uint, string>> FindCollectionsAsync(ushort usage, CancellationToken cancellation)
    {
        var selector = HidDevice.GetDeviceSelector(UsagePage, usage, VendorId, ProductId);
        var devices = await DeviceInformation.FindAllAsync(selector, new[] { InstanceIdProperty }, DeviceInformationKind.DeviceInterface)
            .AsTask(cancellation).WaitAsync(cancellation).ConfigureAwait(false);
        return devices.Where(device => device.IsEnabled && IsReceiverInterface(device.Id))
            .Select(device => (Path: device.Id,
                Parent: GetReceiverParent(device.Properties.GetValueOrDefault(InstanceIdProperty) as string)))
            .Where(item => item.Parent.HasValue).ToLookup(item => item.Parent!.Value, item => item.Path);
    }

    internal static bool IsReceiverInterface(string path)
    {
        return MatchesReceiverId(path, @"\\?\HID#VID_046D&PID_C52B");
    }

    private static bool MatchesReceiverId(string id, string prefix)
    {
        return id.Length > prefix.Length
               && id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
               && id[prefix.Length] is '&' or '#' or '\\';
    }

    private static unsafe uint? GetReceiverParent(string? instanceId)
    {
        if (string.IsNullOrEmpty(instanceId))
        {
            return null;
        }

        uint parent;
        fixed (char* id = instanceId)
        {
            if (PInvoke.CM_Locate_DevNode(out var child, id, 0) != 0 || PInvoke.CM_Get_Parent(out parent, child, 0) != 0)
            {
                return null;
            }
        }

        Span<char> buffer = stackalloc char[200];
        if (PInvoke.CM_Get_Device_IDW(parent, buffer, 0) != 0)
        {
            return null;
        }

        var end = buffer.IndexOf('\0');
        return end > 0 && MatchesReceiverId(buffer[..end].ToString(), @"USB\VID_046D&PID_C52B") ? parent : null;
    }

    private static FileStream? OpenReports(string path, ushort usage, int length, FileAccess access)
    {
        var rights = access == FileAccess.Read ? GenericRead : GenericRead | GenericWrite;
        SafeFileHandle? handle = CreateFileW(path, rights, ShareReadWrite, 0, OpenExisting, OpenOverlapped, 0);

        try
        {
            if (handle.IsInvalid || !HasReportShape(handle, usage, length))
            {
                return null;
            }

            var stream = new FileStream(handle, access, bufferSize: 1, isAsync: true);
            handle = null;
            return stream;
        }
        finally
        {
            handle?.Dispose();
        }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFileW(
        string path,
        uint access,
        uint share,
        nint securityAttributes,
        uint disposition,
        uint flags,
        nint templateFile);

    private static unsafe bool HasReportShape(SafeFileHandle handle, ushort usage, int length)
    {
        var attributes = new HIDD_ATTRIBUTES { Size = (uint)sizeof(HIDD_ATTRIBUTES) };
        if (!PInvoke.HidD_GetAttributes(new HANDLE(handle.DangerousGetHandle()), &attributes)
            || attributes.VendorID != VendorId
            || attributes.ProductID != ProductId
            || !PInvoke.HidD_GetPreparsedData(handle, out var data))
        {
            return false;
        }

        try
        {
            return PInvoke.HidP_GetCaps(data, out var caps).Value == HidpSuccess
                   && caps.UsagePage == UsagePage
                   && caps.Usage == usage
                   && caps.InputReportByteLength == length
                   && (usage != ShortUsage || caps.OutputReportByteLength == length);
        }
        finally
        {
            _ = PInvoke.HidD_FreePreparsedData(data);
        }
    }

    private static async Task<byte[]?> ExchangeAsync(
        Stream shortReports,
        Stream longReports,
        byte[] request,
        CancellationToken cancellation)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        pending.CancelAfter(ReplyTimeout);
        try
        {
            await shortReports.WriteAsync(request, pending.Token).ConfigureAwait(false);
            var shortReply = ReadReplyAsync(shortReports, LogitechBattery.ShortReportLength, request, pending.Token);
            var longReply = ReadReplyAsync(longReports, LogitechBattery.LongReportLength, request, pending.Token);
            try
            {
                var completed = await Task.WhenAny(shortReply, longReply).ConfigureAwait(false);
                var reply = await completed.ConfigureAwait(false);
                return LogitechBattery.IsErrorResponse(reply) ? null : reply;
            }
            finally
            {
                pending.Cancel();
                try
                {
                    await Task.WhenAll(shortReply, longReply).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (pending.IsCancellationRequested)
                {
                }
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return null;
        }
    }

    private static async Task<byte[]> ReadReplyAsync(Stream reports, int length, byte[] request, CancellationToken cancellation)
    {
        var response = new byte[length];
        while (true)
        {
            var read = await reports.ReadAsync(response, cancellation).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("The receiver disconnected.");
            }

            if (read == length && LogitechBattery.MatchesResponse(request, response))
            {
                return response;
            }
        }
    }
}
