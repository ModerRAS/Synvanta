namespace MyGardenWorld.Game.ShareRewards;

/// <summary>Read-only preflight-facing port for the share cultivation cooldown file.</summary>
public interface IShareRewardCultivationCooldownReadStore
{
    ShareRewardCooldownFileRead Read();
    ShareRewardCooldownFileRead ReadUnderLease();
}
