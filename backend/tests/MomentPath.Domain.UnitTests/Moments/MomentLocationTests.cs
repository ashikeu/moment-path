using MomentPath.Domain.Common;
using MomentPath.Domain.Moments;

namespace MomentPath.Domain.UnitTests.Moments;

/// <summary>
/// Tests for the location anchor and its allowance.
/// </summary>
/// <remarks>
/// This is where the photo limits are actually enforced, and the limits gate a paid entitlement, so
/// the tests are written against the rules the user stated rather than against the implementation.
/// The sequence that matters most is the one the user described in words: cross the free limit,
/// delete a photo, upload again, and the upload costs an ad.
/// </remarks>
public sealed class MomentLocationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private static readonly Guid UserId = Guid.CreateVersion7();

    /// <summary>Dhaka, which is where every fixture in this project is.</summary>
    private const double Latitude = 23.8103;
    private const double Longitude = 90.4125;

    private static MomentLocation Create() =>
        MomentLocation.Create(UserId, Latitude, Longitude, Now);

    /// <summary>Fills the free tier, leaving the next upload ad-gated.</summary>
    private static MomentLocation WithFreeTierSpent()
    {
        var location = Create();

        for (var i = 0; i < MomentLimits.FreeMediaUploadsPerLocation; i++)
        {
            location.RegisterMediaUpload(adWasVerified: false, Now);
        }

        return location;
    }

    /// <summary>Fills every stored slot, so only a deletion can make room.</summary>
    private static MomentLocation WithCapacityFull()
    {
        var location = WithFreeTierSpent();

        while (location.StoredMediaCount < MomentLimits.MaxStoredMediaPerLocation)
        {
            location.RegisterMediaUpload(adWasVerified: true, Now);
        }

        return location;
    }

    [Fact]
    public void Create_StartsWithTheWholeAllowanceAvailable()
    {
        var location = Create();

        Assert.Equal(0, location.FreeUploadsUsed);
        Assert.Equal(0, location.StoredMediaCount);
        Assert.Equal(MomentLimits.FreeMediaUploadsPerLocation, location.FreeUploadsRemaining);
        Assert.Equal(MomentLimits.MaxStoredMediaPerLocation, location.CapacityRemaining);
        Assert.Equal(MediaUploadVerdict.Free, location.NextUploadVerdict());
    }

    [Fact]
    public void Create_RefusesAnInvalidCoordinate()
    {
        Assert.Throws<DomainException>(() => MomentLocation.Create(UserId, 91, Longitude, Now));
        Assert.Throws<DomainException>(() => MomentLocation.Create(UserId, Latitude, 181, Now));
        Assert.Throws<DomainException>(
            () => MomentLocation.Create(UserId, double.NaN, Longitude, Now));
    }

    [Fact]
    public void Create_RefusesAnOwnerlessLocation()
    {
        Assert.Throws<DomainException>(
            () => MomentLocation.Create(Guid.Empty, Latitude, Longitude, Now));
    }

    [Fact]
    public void Upload_TheFirstTwoAreFree()
    {
        var location = Create();

        Assert.Equal(
            MediaUploadVerdict.Free,
            location.RegisterMediaUpload(adWasVerified: false, Now));

        Assert.Equal(
            MediaUploadVerdict.Free,
            location.RegisterMediaUpload(adWasVerified: false, Now));

        Assert.Equal(2, location.FreeUploadsUsed);
        Assert.Equal(2, location.StoredMediaCount);
    }

    [Fact]
    public void Upload_AfterTheFreeTierTheVerdictIsAnAd()
    {
        var location = WithFreeTierSpent();

        Assert.Equal(MediaUploadVerdict.RequiresAd, location.NextUploadVerdict());
        Assert.Equal(0, location.FreeUploadsRemaining);
    }

    [Fact]
    public void Upload_IsRefusedPastTheFreeTierWithoutAVerifiedAd()
    {
        // The approved rules forbid trusting a client's claim to have watched an ad, so the only
        // way past this is a server-verified entitlement.
        var location = WithFreeTierSpent();

        Assert.Throws<DomainException>(
            () => location.RegisterMediaUpload(adWasVerified: false, Now));

        // And nothing was consumed by the attempt.
        Assert.Equal(2, location.StoredMediaCount);
    }

    [Fact]
    public void Upload_IsAllowedPastTheFreeTierWithAVerifiedAd()
    {
        var location = WithFreeTierSpent();

        Assert.Equal(
            MediaUploadVerdict.RequiresAd,
            location.RegisterMediaUpload(adWasVerified: true, Now));

        Assert.Equal(3, location.StoredMediaCount);

        // An ad-funded upload does not consume a free slot, because there are none left to consume.
        Assert.Equal(2, location.FreeUploadsUsed);
    }

    [Fact]
    public void Upload_StopsAtTheCeilingEvenWithAnAd()
    {
        // The one limit an ad cannot lift.
        var location = WithCapacityFull();

        Assert.Equal(MediaUploadVerdict.AtCapacity, location.NextUploadVerdict());
        Assert.Equal(0, location.CapacityRemaining);

        Assert.Throws<DomainException>(
            () => location.RegisterMediaUpload(adWasVerified: true, Now));
    }

    [Fact]
    public void Upload_TheCeilingIsFiveStoredItems()
    {
        var location = WithCapacityFull();

        Assert.Equal(MomentLimits.MaxStoredMediaPerLocation, location.StoredMediaCount);
        Assert.Equal(5, location.StoredMediaCount);
    }

    [Fact]
    public void Removal_FreesCapacityButNeverRefundsAFreeUpload()
    {
        // The user's own sequence: "if user cross free limit and then remove photo and reupload
        // then cost ads". Removal makes room, and the room is not free.
        var location = WithCapacityFull();

        location.RegisterMediaRemoved(Now);

        Assert.Equal(4, location.StoredMediaCount);
        Assert.Equal(1, location.CapacityRemaining);

        // The free tier stayed spent.
        Assert.Equal(MomentLimits.FreeMediaUploadsPerLocation, location.FreeUploadsUsed);
        Assert.Equal(0, location.FreeUploadsRemaining);
        Assert.Equal(MediaUploadVerdict.RequiresAd, location.NextUploadVerdict());
    }

    [Fact]
    public void Removal_ThenReuploadCostsAnAd()
    {
        // The same sequence, carried through to the upload. This is the test that would fail if
        // deleting ever refunded the free tier.
        var location = WithCapacityFull();

        location.RegisterMediaRemoved(Now);

        Assert.Throws<DomainException>(
            () => location.RegisterMediaUpload(adWasVerified: false, Now));

        Assert.Equal(
            MediaUploadVerdict.RequiresAd,
            location.RegisterMediaUpload(adWasVerified: true, Now));
    }

    [Fact]
    public void Removal_DeletingEverythingStillLeavesTheFreeTierSpent()
    {
        // The loophole this closes: if deleting refunded free uploads, a user could clear a
        // location and start again, making the free tier renewable and therefore unlimited.
        var location = WithCapacityFull();

        while (location.StoredMediaCount > 0)
        {
            location.RegisterMediaRemoved(Now);
        }

        Assert.Equal(0, location.StoredMediaCount);
        Assert.Equal(MomentLimits.MaxStoredMediaPerLocation, location.CapacityRemaining);
        Assert.Equal(0, location.FreeUploadsRemaining);
        Assert.Equal(MediaUploadVerdict.RequiresAd, location.NextUploadVerdict());
    }

    [Fact]
    public void Removal_FromAnEmptyLocationIsRefused()
    {
        Assert.Throws<DomainException>(() => Create().RegisterMediaRemoved(Now));
    }

    [Fact]
    public void Removal_CannotDriveTheStoredCountNegative()
    {
        var location = Create();

        location.RegisterMediaUpload(adWasVerified: false, Now);
        location.RegisterMediaRemoved(Now);

        Assert.Equal(0, location.StoredMediaCount);
        Assert.Throws<DomainException>(() => location.RegisterMediaRemoved(Now));
    }

    [Fact]
    public void Verdict_IsStatedBeforeTheUploadAndMatchesIt()
    {
        // The price has to be knowable before the user captures; the worst moment to learn an
        // upload needs an ad is once the photo has been taken.
        var location = Create();

        for (var i = 0; i < MomentLimits.MaxStoredMediaPerLocation; i++)
        {
            var predicted = location.NextUploadVerdict();
            var actual = location.RegisterMediaUpload(
                adWasVerified: predicted == MediaUploadVerdict.RequiresAd,
                Now);

            Assert.Equal(predicted, actual);
        }

        Assert.Equal(MediaUploadVerdict.AtCapacity, location.NextUploadVerdict());
    }

    [Fact]
    public void Verdict_ReadingItChangesNothing()
    {
        var location = Create();

        location.NextUploadVerdict();
        location.NextUploadVerdict();

        Assert.Equal(0, location.FreeUploadsUsed);
        Assert.Equal(0, location.StoredMediaCount);
    }

    [Fact]
    public void Radius_ACaptureMetresAwayIsTheSamePlace()
    {
        var location = Create();

        // About 11 m north.
        Assert.True(location.IsWithinRadiusOf(Latitude + 0.0001, Longitude));
    }

    [Fact]
    public void Radius_ACaptureJustInsideTheRadiusIsTheSamePlace()
    {
        var location = Create();

        // Roughly 89 m north, inside 100 m.
        Assert.True(location.IsWithinRadiusOf(Latitude + 0.0008, Longitude));
    }

    [Fact]
    public void Radius_ACaptureWellOutsideIsADifferentPlace()
    {
        var location = Create();

        // Roughly 330 m north.
        Assert.False(location.IsWithinRadiusOf(Latitude + 0.003, Longitude));
    }

    [Fact]
    public void Radius_IsMeasuredFromTheOriginalAnchorAndNotRecentred()
    {
        // The anchor does not drift. If it re-centred on each capture, a sequence of steps each
        // within 100 m of the last would walk one allowance down a street, so two places 300 m
        // apart would share it.
        var location = Create();

        Assert.True(location.IsWithinRadiusOf(Latitude + 0.0008, Longitude));

        location.RegisterMediaUpload(adWasVerified: false, Now);

        Assert.Equal(Latitude, location.Latitude);
        Assert.Equal(Longitude, location.Longitude);
        Assert.False(location.IsWithinRadiusOf(Latitude + 0.0016, Longitude));
    }

    [Fact]
    public void UpdatedAt_MovesOnlyWhenSomethingChanged()
    {
        var location = Create();
        var later = Now.AddMinutes(5);

        Assert.Equal(Now, location.UpdatedAt);

        location.RegisterMediaUpload(adWasVerified: false, later);

        Assert.Equal(later, location.UpdatedAt);
    }

    // ---- Replacing one file with another (D-52) ----

    [Fact]
    public void Replacement_IsNeverRefusedForCapacity()
    {
        // The case NextUploadVerdict gets wrong, and the reason replacement has its own verdict: a
        // user holding five photos may always swap one, because the swap gives a slot back before
        // it takes one.
        var location = WithCapacityFull();

        Assert.Equal(MediaUploadVerdict.AtCapacity, location.NextUploadVerdict());
        Assert.Equal(MediaUploadVerdict.RequiresAd, location.NextReplacementVerdict());

        var verdict = location.RegisterMediaReplacement(adWasVerified: true, Now);

        Assert.Equal(MediaUploadVerdict.RequiresAd, verdict);
        Assert.Equal(MomentLimits.MaxStoredMediaPerLocation, location.StoredMediaCount);
    }

    [Fact]
    public void Replacement_LeavesTheStoredCountAloneAndStillSpendsTheFreeTier()
    {
        var location = Create();

        location.RegisterMediaUpload(adWasVerified: false, Now);

        Assert.Equal(1, location.StoredMediaCount);
        Assert.Equal(1, location.FreeUploadsUsed);

        // One file replaced one file, so the stored count cancels out; an upload happened, so the
        // free tier is spent. That asymmetry is D-49's rule rather than an oversight.
        var verdict = location.RegisterMediaReplacement(adWasVerified: false, Now);

        Assert.Equal(MediaUploadVerdict.Free, verdict);
        Assert.Equal(1, location.StoredMediaCount);
        Assert.Equal(2, location.FreeUploadsUsed);
    }

    [Fact]
    public void Replacement_CostsAnAdOnceTheFreeTierIsSpent()
    {
        var location = WithFreeTierSpent();

        Assert.Throws<DomainException>(
            () => location.RegisterMediaReplacement(adWasVerified: false, Now));

        Assert.Equal(MediaUploadVerdict.RequiresAd,
            location.RegisterMediaReplacement(adWasVerified: true, Now));
    }

    [Fact]
    public void Replacement_IsRefusedWhenThereIsNothingStoredToReplace()
    {
        Assert.Throws<DomainException>(
            () => Create().RegisterMediaReplacement(adWasVerified: true, Now));
    }

    [Fact]
    public void Replacement_DoesNotRefillTheFreeTierEither()
    {
        // The loophole, checked on this path too: if a replacement refunded the removal, swapping
        // the same photo repeatedly would be free for ever.
        var location = WithFreeTierSpent();

        for (var i = 0; i < 5; i++)
        {
            location.RegisterMediaReplacement(adWasVerified: true, Now);
        }

        Assert.Equal(0, location.FreeUploadsRemaining);
        Assert.Equal(MediaUploadVerdict.RequiresAd, location.NextReplacementVerdict());
    }
}
