using System;

namespace ServerPlugin.Ports;

/// <summary>
/// One faction as the command code sees it, without any game type. The tag and name are exactly
/// what the game holds.
/// </summary>
public readonly struct FactionRecord : IEquatable<FactionRecord>
{
    public FactionRecord(long factionId, string tag, string name, bool isNpc)
    {
        FactionId = factionId;
        Tag = tag;
        Name = name;
        IsNpc = isNpc;
    }

    /// <summary>The faction id, which is also the id of the faction's bank account.</summary>
    public long FactionId { get; }

    public string Tag { get; }

    public string Name { get; }

    public bool IsNpc { get; }

    public bool Equals(FactionRecord other) =>
        FactionId == other.FactionId
        && string.Equals(Tag, other.Tag, StringComparison.Ordinal)
        && string.Equals(Name, other.Name, StringComparison.Ordinal)
        && IsNpc == other.IsNpc;

    public override bool Equals(object obj) => obj is FactionRecord other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = FactionId.GetHashCode();
            hash = (hash * 397) ^ (Tag == null ? 0 : StringComparer.Ordinal.GetHashCode(Tag));
            hash = (hash * 397) ^ (Name == null ? 0 : StringComparer.Ordinal.GetHashCode(Name));
            hash = (hash * 397) ^ IsNpc.GetHashCode();
            return hash;
        }
    }

    public static bool operator ==(FactionRecord left, FactionRecord right) => left.Equals(right);

    public static bool operator !=(FactionRecord left, FactionRecord right) => !left.Equals(right);
}
