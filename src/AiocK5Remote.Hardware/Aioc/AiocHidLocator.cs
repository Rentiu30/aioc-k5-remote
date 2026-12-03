// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>The outcome of <see cref="AiocHidLocator.Locate"/>.</summary>
/// <param name="Client">The client of the found device, or <see langword="null"/> when none is available.</param>
/// <param name="Reason">Why no device is available, or <see langword="null"/>.</param>
/// <param name="FirmwareHint">The USB <c>bcdDevice</c> read from sysfs (for example <c>0100</c>), when readable.</param>
public sealed record AiocHidLocation(AiocHidClient? Client, string? Reason, string? FirmwareHint = null)
{
    /// <summary>Gets a value indicating whether a device was found.</summary>
    public bool Available => Client is not null;
}

/// <summary>
/// Finds the AIOC's HID interface. The setting is <c>auto</c> (scan <c>/dev/hidraw*</c> for VID 1209 PID 7388 with a
/// valid MAGIC register; Linux only), <c>simulator</c>, <c>none</c>, or an explicit device path.
/// </summary>
public static class AiocHidLocator
{
    /// <summary>Scan the hidraw nodes.</summary>
    public const string Auto = "auto";

    /// <summary>Use <see cref="SimulatedAiocHidDevice"/>.</summary>
    public const string Simulator = "simulator";

    /// <summary>Do not use the HID interface.</summary>
    public const string None = "none";

    /// <summary>Find the device for a setting. Never throws for a missing or unusable device; it reports a reason.</summary>
    /// <param name="setting">The <c>Aioc.Hid</c> setting.</param>
    /// <param name="simulator">Factory of the simulated device; <see langword="null"/> for a new <see cref="SimulatedAiocHidDevice"/>.</param>
    /// <returns>The location.</returns>
    public static AiocHidLocation Locate(string setting, Func<IHidrawDevice>? simulator = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(setting);
        if (string.Equals(setting, None, StringComparison.OrdinalIgnoreCase))
        {
            return new AiocHidLocation(null, "The AIOC HID interface is disabled in the configuration (Aioc.Hid=none).");
        }

        if (string.Equals(setting, Simulator, StringComparison.OrdinalIgnoreCase))
        {
            return Check(simulator?.Invoke() ?? new SimulatedAiocHidDevice(), null);
        }

        if (!OperatingSystem.IsLinux())
        {
            return new AiocHidLocation(null, "The AIOC HID interface (hidraw) is only available on Linux.");
        }

        if (!string.Equals(setting, Auto, StringComparison.OrdinalIgnoreCase))
        {
            return OpenExplicit(setting);
        }

        return Scan(
            Directory.Exists("/dev") ? Directory.GetFiles("/dev", "hidraw*").Order(StringComparer.Ordinal) : [],
            path =>
            {
                var device = NativeHidrawDevice.Open(path);
                try
                {
                    var (_, vendor, product) = device.GetRawInfo();
                    return (device, vendor, product);
                }
                catch
                {
                    device.Dispose();
                    throw;
                }
            });
    }

    /// <summary>Scan candidate nodes (the testable core of <c>auto</c>).</summary>
    /// <param name="paths">Candidate device paths, in order.</param>
    /// <param name="open">Opens a node and returns its USB ids; may throw <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.</param>
    /// <returns>The first node with the AIOC ids and a valid MAGIC, or the reason none was found.</returns>
    public static AiocHidLocation Scan(IEnumerable<string> paths, Func<string, (IHidrawDevice Device, ushort Vendor, ushort Product)> open)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(open);
        var problems = new List<string>();
        int candidates = 0;
        foreach (var path in paths)
        {
            candidates++;
            (IHidrawDevice Device, ushort Vendor, ushort Product) node;
            try
            {
                node = open(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{path}: {ex.Message}");
                continue;
            }

            if (node.Vendor != AiocDefaults.UsbVid || node.Product != AiocDefaults.UsbPid)
            {
                node.Device.Dispose();
                continue;
            }

            var location = Check(node.Device, FirmwareHint(path));
            if (location.Available)
            {
                return location;
            }

            problems.Add($"{path}: {location.Reason}");
        }

        string reason = candidates == 0
            ? "No hidraw device exists (pass /dev/hidrawN of the AIOC into the container)."
            : "No AIOC (USB 1209:7388 with firmware 1.3 or later) was found among the hidraw devices.";
        return new AiocHidLocation(null, problems.Count == 0 ? reason : $"{reason} {string.Join("; ", problems)}");
    }

    private static AiocHidLocation OpenExplicit(string path)
    {
        try
        {
            return Check(NativeHidrawDevice.Open(path), FirmwareHint(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AiocHidLocation(null, ex.Message);
        }
    }

    private static AiocHidLocation Check(IHidrawDevice device, string? firmwareHint)
    {
        var client = new AiocHidClient(device);
        try
        {
            if (client.HasValidMagic())
            {
                return new AiocHidLocation(client, null, firmwareHint);
            }

            client.Dispose();
            return new AiocHidLocation(null, $"{device.Path} does not answer with the AIOC register interface (firmware 1.3 or later needed).");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or ObjectDisposedException)
        {
            client.Dispose();
            return new AiocHidLocation(null, $"{device.Path}: {ex.Message}");
        }
    }

    // /sys/class/hidraw/hidrawN/device is the HID device; two levels up is the USB device with bcdDevice.
    private static string? FirmwareHint(string devicePath)
    {
        try
        {
            var name = System.IO.Path.GetFileName(devicePath);
            var file = $"/sys/class/hidraw/{name}/device/../../bcdDevice";
            return File.Exists(file) ? File.ReadAllText(file).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
