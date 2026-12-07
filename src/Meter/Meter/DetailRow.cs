namespace DpsMeter.Meter;

/// <summary>A line of the detail tables: skills or buffs.</summary>
public interface IDetailRow
{
    uint Code { get; }
    string Name { get; }
    bool Periodic { get; }
    double Share { get; }
}
