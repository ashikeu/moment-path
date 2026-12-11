using Microsoft.Extensions.Logging;

namespace MomentPath.Application.Moments;

/// <summary>
/// The ad entitlement in force while no ad provider has been chosen: nobody has watched anything.
/// </summary>
/// <remarks>
/// <para>
/// <strong>It answers no, always, and that is the correct behaviour rather than a stub.</strong>
/// The approved rules require rewarded ads to be verified server-side and forbid trusting a client
/// callback as proof. No provider has been selected (I-12), so there is nothing the server can
/// verify an ad against - and the only honest answer to "has this user earned an extra upload?" is
/// no.
/// </para>
/// <para>
/// The alternative, and the reason this type exists rather than a boolean parameter, is accepting
/// the client's word until Phase 11. That would be a monetisation hole shipped by accident: free
/// photos for anybody who sent <c>adWatched: true</c>, discovered by whoever noticed first.
/// Refusing instead makes the missing provider visible as a refused upload rather than invisible
/// as a free one.
/// </para>
/// <para>
/// Every refusal is logged at warning level, because during Phase 5 each one is a user who hit the
/// free limit and could not get past it - which is exactly the signal that says when the ad work
/// has become urgent.
/// </para>
/// </remarks>
public sealed class NoRewardedAdProvider(ILogger<NoRewardedAdProvider> logger)
    : IRewardedAdEntitlement
{
    public Task<bool> TryConsumeAsync(
        Guid userId,
        Guid locationId,
        CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "An ad-gated upload was refused for user {UserId} at location {LocationId}: no " +
            "rewarded-ad provider is configured (I-12).",
            userId,
            locationId);

        return Task.FromResult(false);
    }
}
