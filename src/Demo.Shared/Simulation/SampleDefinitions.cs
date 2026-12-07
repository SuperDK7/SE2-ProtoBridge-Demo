namespace Demo.Shared.Simulation;

/// <summary>
/// Base class for our simulated Space Engineers 2 definitions.
/// </summary>
/// <remarks>
/// Notice that <see cref="MassKg"/> has a <c>private set</c> accessor on the <b>base class</b>!
/// Many real Space Engineers 2 / VRage definitions declare setters as <c>private</c> or <c>protected</c>
/// on an ancestor type. <c>SE2-ProtoBridge-Core</c>'s <c>BridgeReflectionHelpers</c> and
/// <c>VanillaDefinitionSnapshotStore</c> automatically walk the inheritance hierarchy to snapshot,
/// mutate, and restore base-class private setters safely.
/// </remarks>
internal abstract class SimulatedDefinitionBase
{
    protected SimulatedDefinitionBase(string id, string displayName, float massKg)
    {
        Id = id;
        DisplayName = displayName;
        MassKg = massKg;
    }

    public string Id { get; }

    public string DisplayName { get; }

    // Intentionally private set on the base class to demonstrate base-class reflection snapshotting!
    public float MassKg { get; private set; }
}

/// <summary>
/// Simulated hydrogen thruster block definition used in Simulated Mode.
/// </summary>
internal sealed class SimulatedThrusterDefinition : SimulatedDefinitionBase
{
    public SimulatedThrusterDefinition()
        : base("LargeGrid_HydrogenThruster", "Large Hydrogen Thruster", massKg: 1450.0f)
    {
    }

    /// <summary>Maximum forward thrust output in kilonewtons (vanilla: 1800 kN).</summary>
    public float MaxThrustKilonewtons { get; private set; } = 1800.0f;

    /// <summary>Fuel consumption multiplier (vanilla: 1.0x).</summary>
    public float FuelConsumptionMultiplier { get; set; } = 1.0f;
}

/// <summary>
/// Simulated ship gatling gun weapon definition used in Simulated Mode.
/// </summary>
internal sealed class SimulatedWeaponDefinition : SimulatedDefinitionBase
{
    public SimulatedWeaponDefinition()
        : base("SmallGrid_Autocannon", "Ship Autocannon", massKg: 320.0f)
    {
    }

    /// <summary>Projectile spread angle deviation in radians (vanilla: 0.015 rad).</summary>
    public float MaxAngleDeviation { get; private set; } = 0.015f;

    /// <summary>Rounds fired per minute (vanilla: 450 RPM).</summary>
    public float RateOfFireRpm { get; set; } = 450.0f;
}
