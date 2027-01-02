namespace ServerPlugin.Features.Grids;

public enum ShipFixerResult
{
    OK,
    TooFewGrids,
    TooManyGrids,
    UnknownProblem,
    OwnedByDifferentPlayer,
    DifferentOwnerOnConnectedGrid,
    GridOccupied,
    ShipFixed,

    /// <summary>It was stuck in something and is at a free place now.</summary>
    ShipFixedMoved,

    /// <summary>It is still stuck: there is no free place near.</summary>
    ShipFixedStuck,

    /// <summary>It is still stuck: it is locked or docked, and keeps its place for that.</summary>
    ShipFixedLocked,
    GridNotFound,
    PlayersWereEjected,
    GridMoving,
    TransferLimitsExceeded,
    Refused,
}

internal static class ShipFixerResults
{
    internal static bool IsFixed(this ShipFixerResult result) =>
        result
            is ShipFixerResult.ShipFixed
                or ShipFixerResult.ShipFixedMoved
                or ShipFixerResult.ShipFixedStuck
                or ShipFixerResult.ShipFixedLocked;
}
