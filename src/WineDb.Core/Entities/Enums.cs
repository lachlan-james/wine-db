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
    Notes
}

public enum BatchStatus
{
    Created,
    InProgress,
    Completed,
    Failed,
    Cancelled
}
