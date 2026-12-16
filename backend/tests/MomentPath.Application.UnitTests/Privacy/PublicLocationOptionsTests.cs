using Microsoft.Extensions.Options;
using MomentPath.Application.Privacy;
using MomentPath.Domain.Moments;
using MomentPath.Domain.Privacy;

namespace MomentPath.Application.UnitTests.Privacy;

/// <summary>
/// Tests for the key's configuration and the single seam that reads it (I-38).
/// </summary>
/// <remarks>
/// Every rejection here is a start-up failure rather than a publish-time one, which is the point:
/// the honest outcomes when a user makes something public are "done" and "refused", not "stored
/// with no approximated point", which is a row that looks published and has nowhere to be drawn.
/// </remarks>
public sealed class PublicLocationOptionsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);

    private static readonly PublicLocationOptionsValidator Validator = new();

    private static string Key(int bytes) =>
        Convert.ToBase64String(Enumerable.Range(0, bytes).Select(i => (byte)i).ToArray());

    private static ValidateOptionsResult Validate(string secret) =>
        Validator.Validate(null, new PublicLocationOptions { Secret = secret });

    private static MomentLocation Place() =>
        MomentLocation.Create(Guid.CreateVersion7(), 23.8103, 90.4125, Now);

    [Fact]
    public void AKeyOfTheRightLengthIsAccepted()
    {
        Assert.True(Validate(Key(PublicLocationProjector.MinimumSecretBytes)).Succeeded);
    }

    [Fact]
    public void AKeyThatIsNotBase64IsRefusedAtStartUp()
    {
        var result = Validate("this is not base64 and is plenty long enough to look like a key");

        Assert.True(result.Failed);
        Assert.Contains("base64", result.FailureMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AKeyThatIsTooShortOnceDecodedIsRefused()
    {
        // The rule is written on the decoded bytes, not on the string, and this is the case a
        // character count would wave through: forty characters of base64, twenty-eight bytes of
        // key. Base64 is always about a third longer than what it encodes, so "long enough to
        // read" and "long enough to be a key" are simply different questions.
        var secret = Key(28);

        Assert.True(secret.Length > PublicLocationProjector.MinimumSecretBytes);

        var result = Validate(secret);

        Assert.True(result.Failed);
        Assert.Contains("28 bytes", result.FailureMessage);
    }

    [Fact]
    public void AMissingKeyIsRefused()
    {
        Assert.True(Validate(string.Empty).Failed);
    }

    [Fact]
    public void ARefusalNeverEchoesTheKeyItRefused()
    {
        // A misconfigured secret is still a secret, and a start-up failure lands in whatever
        // collects logs (S-07).
        var secret = Key(28);

        Assert.DoesNotContain(secret, Validate(secret).FailureMessage);
        Assert.DoesNotContain(
            "almost-base64!!",
            Validate("almost-base64!!").FailureMessage);
    }

    [Fact]
    public void TheOptionsObjectDoesNotRenderTheKey()
    {
        // Options objects reach logs by accident: a captured scope, a diagnostics page that dumps
        // configuration, an exception message interpolating the thing it failed on.
        var options = new PublicLocationOptions { Secret = Key(32) };

        Assert.DoesNotContain(options.Secret, options.ToString());
        Assert.Contains("redacted", options.ToString());
    }

    [Fact]
    public void ThePublisherGivesAPlaceAPointAndThenKeepsIt()
    {
        var publisher = new PublicLocationPublisher(
            Options.Create(new PublicLocationOptions { Secret = Key(32) }));

        var place = Place();

        var first = publisher.Publish(place, Now);

        Assert.True(place.HasPublicLocation);

        // Publishing again must not resample. The guarantee lives in the domain; this asserts the
        // seam does not route around it.
        Assert.Equal(first, publisher.Publish(place, Now.AddDays(30)));
        Assert.Equal(Now, place.PublicLocationPublishedAt);
    }

    [Fact]
    public void TwoPublishersOnOneKeyAgree()
    {
        // What makes the key the key: a restarted process must publish the same point for the same
        // place, or every tile and cache disagrees with every other.
        var options = Options.Create(new PublicLocationOptions { Secret = Key(32) });

        var place = Place();
        var other = MomentLocation.Create(place.UserId, 23.8103, 90.4125, Now);

        // **This assertion was reversed by D-84, and the reversal is the feature.** Two anchor
        // rows of one user at one coordinate are two places in one privacy cell, and two places in
        // one cell publish one point - which is what stops a cluster of a user's nearby places
        // being averaged into the neighbourhood they surround. Until then the key was the anchor
        // and this demanded they differ.
        Assert.Equal(
            new PublicLocationPublisher(options).Publish(place, Now),
            new PublicLocationPublisher(options).Publish(other, Now));

        var again = MomentLocation.Create(place.UserId, 23.8103, 90.4125, Now);

        Assert.Equal(
            new PublicLocationPublisher(options).Publish(again, Now),
            new PublicLocationPublisher(options).Publish(again, Now));
    }
}
