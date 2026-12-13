using System;

namespace ServerPlugin.Ports;

/// <summary>
/// One player or identity as the command code sees it, without any game type. The name is
/// exactly what the game holds, so it can be null for an identity that has none.
/// </summary>
public readonly struct PlayerRecord : IEquatable<PlayerRecord>
{
    public PlayerRecord(ulong steamId, long identityId, string name, bool isOnline, bool isNpc)
    {
        SteamId = steamId;
        IdentityId = identityId;
        Name = name;
        IsOnline = isOnline;
        IsNpc = isNpc;
    }

    /// <summary>The Steam id, or 0 when the identity has none.</summary>
    public ulong SteamId { get; }

    public long IdentityId { get; }

    public string Name { get; }

    public bool IsOnline { get; }

    public bool IsNpc { get; }

    public bool Equals(PlayerRecord other) =>
        SteamId == other.SteamId
        && IdentityId == other.IdentityId
        && string.Equals(Name, other.Name, StringComparison.Ordinal)
        && IsOnline == other.IsOnline
        && IsNpc == other.IsNpc;

    public override bool Equals(object obj) => obj is PlayerRecord other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = SteamId.GetHashCode();
            hash = (hash * 397) ^ IdentityId.GetHashCode();
            hash = (hash * 397) ^ (Name == null ? 0 : StringComparer.Ordinal.GetHashCode(Name));
            hash = (hash * 397) ^ IsOnline.GetHashCode();
            hash = (hash * 397) ^ IsNpc.GetHashCode();
            return hash;
        }
    }

    public static bool operator ==(PlayerRecord left, PlayerRecord right) => left.Equals(right);

    public static bool operator !=(PlayerRecord left, PlayerRecord right) => !left.Equals(right);
}
