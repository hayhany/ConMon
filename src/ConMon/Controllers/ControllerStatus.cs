using System;

namespace ConMon.Controllers;

/// <summary>Battery state of one connected controller.</summary>
internal sealed class ControllerStatus
{
    /// <summary>Stable identity used to merge duplicate links and remember warnings.</summary>
    public string Key { get; set; }

    public string Name { get; set; }

    /// <summary>0..100. For approximate readings this is a representative value for the level.</summary>
    public int Percent { get; set; }

    public bool Charging { get; set; }

    public bool Full { get; set; }

    /// <summary>Set when only a coarse level is known (XInput: Empty/Low/Medium/Full).</summary>
    public string ApproximateLevel { get; set; }

    public bool IsApproximate => ApproximateLevel != null;

    /// <summary>The reading came over USB (preferred when a controller is on USB and Bluetooth at once).</summary>
    public bool ViaUsb { get; set; }

    public DateTime SeenUtc { get; set; }

    public ControllerStatus Clone() => (ControllerStatus)MemberwiseClone();

    /// <summary>One line for the tooltip/menu, e.g. "DualSense: 55% (charging)".</summary>
    public string Describe()
    {
        string level = IsApproximate ? ApproximateLevel : $"{Percent}%";
        if (Full) level += " (full)";
        else if (Charging) level += " (charging)";
        return $"{Name}: {level}";
    }

    public override string ToString() => Describe();
}
