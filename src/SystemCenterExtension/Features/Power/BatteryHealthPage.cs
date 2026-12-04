// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Devices.Power;
using Windows.System.Power;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class BatteryHealthPage : SystemCenterListPage
{
    private const string Section = "Battery health";
    private static readonly Lock ReportGate = new();

    internal BatteryHealthPage(SystemCenterService service)
        : base(service)
    {
        this.Id = CommandIds.Pages.BatteryHealth;
        this.Title = "Battery details";
        this.Name = "Show battery health";
        this.Icon = Icons.BatteryOutline;
        this.PlaceholderText = "Search battery details";
    }

    public override IListItem[] GetItems()
    {
        var power = this.Service.GetPowerStatus();
        try
        {
            var report = Battery.AggregateBattery?.GetReport();
            return this.BuildItems(
                report?.Status, power.BatteryPercent, report?.RemainingCapacityInMilliwattHours, report?.FullChargeCapacityInMilliwattHours,
                report?.DesignCapacityInMilliwattHours);
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Read battery health", ex);
            return this.BuildItems(null, power.BatteryPercent, null, null, null);
        }
    }

    private IListItem[] BuildItems(BatteryStatus? status, int? percent, int? remaining, int? fullCharge, int? design)
    {
        var batteryIcon = Icons.BatteryOutline;
        if (status == BatteryStatus.NotPresent)
        {
            return [StatusItem("No battery detected", string.Empty, Section, batteryIcon)];
        }

        var charge = StatusItem(
            "Battery charge", percent is not null ? $"{percent}%" : "Unavailable", Section,
            percent is int level ? Icons.BatteryLevel(level) : batteryIcon);
        UpdatePercentageMeter(charge, percent);

        var health = CapacityRatio(fullCharge, design);
        return
        [
            charge,
            StatusItem(
                "Estimated battery health", health is { } ratio ? $"{ratio:P0} of design capacity" : "Capacity estimate unavailable",
                Section, batteryIcon),
            StatusItem("Remaining capacity", CapacityText(remaining is >= 0 ? remaining : null), Section, batteryIcon),
            StatusItem("Full-charge capacity", CapacityText(fullCharge is > 0 ? fullCharge : null), Section, batteryIcon),
            StatusItem("Design capacity", CapacityText(design is > 0 ? design : null), Section, batteryIcon),
            this.CreateReportItem(),
        ];
    }

    internal ListItem CreateReportItem()
    {
        return ActionItem(
            "Open battery report", "Generate and open the Windows battery report", Section, "Open battery report", this.OpenReport,
            Icons.Documents, CommandIds.Actions.BatteryReport);
    }

    internal static double? CapacityRatio(int? fullCharge, int? design)
    {
        return fullCharge is > 0 && design is > 0 ? (double)fullCharge.Value / design.Value : null;
    }

    private static string CapacityText(int? capacity)
    {
        return capacity is int milliwattHours ? $"{milliwattHours / 1000m:0.###} Wh" : "Unavailable";
    }

    private CommandResult OpenReport()
    {
        using var reportLock = ReportGate.EnterScope();
        var path = Path.Combine(Path.GetTempPath(), "SystemCenter-battery-report.html");
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe")) { CreateNoWindow = true };
        start.ArgumentList.Add("/batteryreport");
        start.ArgumentList.Add("/output");
        start.ArgumentList.Add(path);
        using var process = Process.Start(start);
        if (process is null || !process.WaitForExit(8000) || process.ExitCode != 0 || !File.Exists(path))
        {
            return KeepOpenToast("Windows could not generate the battery report.");
        }

        return this.Service.LaunchProcess(path, arguments: null)
            ? CommandResult.Hide()
            : KeepOpenToast("Windows could not open the battery report.");
    }
}
