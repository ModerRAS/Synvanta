namespace MyGardenWorld.Game.LedgerStorage;

/// <summary>Neutral read classification shared by every ledger file store adapter.</summary>
public enum LedgerFileReadKind
{
    Ok,
    Missing,
    Invalid,
}
