namespace WineDb.Core.Entities;

public enum ExtractionState
{
    Pending,
    Extracted,
    NoWines,
    Failed
}

public enum WineColour
{
    Unknown,
    Red,
    White,
    Rose,
    Sparkling,
    Orange,
    Fortified
}

public enum PriceConfidence
{
    Unknown,
    Inferred,
    Stated
}

public enum BatchPhase
{
    Descriptions,
    Notes,
    Verdicts
}

/// <summary>Qualities of a verdict that the 0-5 score alone cannot carry. Divisive in particular is
/// orthogonal to the score: "not for everyone but a hit with those who enjoyed it" is a 3 that some
/// tasters would call a 5, and the flag is what lets the UI say so instead of burying it.</summary>
[Flags]
public enum EnthusiasmFlags
{
    None = 0,
    Unanimous = 1,
    Divisive = 2,
    BestOfFlight = 4,
    WouldBuy = 8,
    Cellarworthy = 16
}

public enum BatchStatus
{
    Created,
    InProgress,
    Completed,
    Failed,
    Cancelled
}
