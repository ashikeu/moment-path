using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace MomentPath.Contracts.Moments;

/// <summary>Who may see a Moment, on the wire.</summary>
/// <remarks>
/// Declared here rather than reusing the domain enum, for the reason the tracking contracts give:
/// these names are published and clients branch on them, so renaming a domain concept must not
/// silently change what devices receive. The absence of a zero member is deliberate - a request
/// that omits the field fails validation rather than defaulting to a visibility nobody chose, and
/// of the three possible defaults two would be a privacy decision made by an omission.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<MomentVisibilityDto>))]
public enum MomentVisibilityDto
{
    [JsonStringEnumMemberName("onlyMe")]
    OnlyMe = 1,
    [JsonStringEnumMemberName("earthMate")]
    EarthMate = 2,
    [JsonStringEnumMemberName("public")]
    Public = 3,
}

/// <summary>What kind of file a Moment carries. Part of the published contract.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MomentMediaKindDto>))]
public enum MomentMediaKindDto
{
    [JsonStringEnumMemberName("photo")]
    Photo = 1,
    [JsonStringEnumMemberName("video")]
    Video = 2,
}

/// <summary>What an upload at a place would cost. Part of the published contract.</summary>
/// <remarks>
/// The client needs all three cases to build a truthful screen: a free upload offers a camera
/// button, one behind an ad offers the ad first, and a place at capacity must not offer either.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<MediaUploadVerdictDto>))]
public enum MediaUploadVerdictDto
{
    [JsonStringEnumMemberName("free")]
    Free = 1,
    [JsonStringEnumMemberName("requiresAd")]
    RequiresAd = 2,
    [JsonStringEnumMemberName("atCapacity")]
    AtCapacity = 3,
}

/// <summary>Which tier paid for a file that is already stored.</summary>
/// <remarks>
/// On a stored asset the verdict enum would read oddly - a file is not "requiring" an ad once the
/// ad has been watched - so the two are separate types. This one is a record of what was spent.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<MediaUploadTierDto>))]
public enum MediaUploadTierDto
{
    [JsonStringEnumMemberName("free")]
    Free = 1,
    [JsonStringEnumMemberName("rewardedAd")]
    RewardedAd = 2,
}

/// <summary>Limits the API applies to Moment requests, in one place.</summary>
public static class MomentApiLimits
{
    public const int ClientIdMaxLength = 64;

    /// <summary>
    /// Letters, digits, hyphen and underscore: a GUID in any format, and nothing needing escaping
    /// in a URL. The same rule the tracking contracts use, because it is the same device
    /// identifier idea.
    /// </summary>
    public const string ClientIdPattern = "^[A-Za-z0-9_-]{1,64}$";

    /// <summary>
    /// A transport guard on the text field's length in UTF-16 code units.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>This is not the product's text limit</strong>, and the difference matters. The
    /// promised limit is 2,000 <em>grapheme clusters</em> (D-51), which the domain enforces by
    /// counting graphemes the way the Flutter client counts them (D-57). A grapheme can be many
    /// code units - a family emoji is eleven - so there is no code-unit number that equals 2,000
    /// graphemes.
    /// </para>
    /// <para>
    /// What this number does is stop a request carrying megabytes of text from being parsed and
    /// counted before being refused. It is set far above any text a person could type as 2,000
    /// graphemes and far below anything worth a server's memory, so text that passes it is still
    /// judged by the real rule and text that fails it was never a caption.
    /// </para>
    /// </remarks>
    public const int TextMaxCodeUnits = 65_536;

    /// <summary>The largest upload any Moment endpoint accepts, before multipart framing.</summary>
    /// <remarks>
    /// Mirrors the domain's video ceiling. It is repeated here rather than referenced because the
    /// contracts assembly deliberately depends on nothing, and because the two serve different
    /// purposes: this is where the request is cut off, and the domain's is where a file is refused.
    /// A request over this limit never reaches a handler, so there is no refusal message to read -
    /// which is why the server-side limit is the one the product's rules are written against.
    /// </remarks>
    public const long MaxUploadBytes = 64L * 1024 * 1024;
}

/// <summary>Where the device says it is now.</summary>
/// <remarks>
/// Sent with an edit so the server can apply D-52: a Moment may be changed only while its owner
/// is still within 100 m of it. The fix is the client's claim, and a claim is all it can ever be -
/// which is why the rule it feeds has no bearing on who may <em>read</em> or delete a Moment, only
/// on the convenience of editing one in place.
/// </remarks>
public sealed class DeviceFixPayload
{
    [Range(-90, 90)]
    public double Latitude { get; init; }

    [Range(-180, 180)]
    public double Longitude { get; init; }

    /// <summary>
    /// Horizontal accuracy radius in metres, as the platform reported it. A fix vaguer than the
    /// 100 m radius establishes nothing and the edit is refused (D-59), so sending an optimistic
    /// number here is the one thing a client must not do.
    /// </summary>
    [Range(0, 100_000)]
    public double AccuracyMeters { get; init; }
}

/// <summary>
/// The scalar fields of a capture. The file, if there is one, travels beside them.
/// </summary>
/// <remarks>
/// <para>
/// A capture is a multipart form rather than JSON, because the bytes of a photo have no business
/// being base64 in a JSON string: it inflates the upload by a third and forces the whole thing
/// into memory before anything can be validated.
/// </para>
/// <para>
/// The file is not a property of this class, which is a consequence of the contracts assembly
/// referencing no framework: <c>IFormFile</c> lives in ASP.NET Core. The controller takes it as a
/// separate parameter, and the arrangement is better than it looks - this type stays something the
/// Flutter client's own models can mirror, and the file stays a stream the server reads once.
/// </para>
/// </remarks>
public sealed class CaptureMomentFields
{
    /// <summary>
    /// The identifier the device generated. Capture is idempotent on it, so a retry after a lost
    /// response resolves to the Moment the first attempt created rather than making a second one.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    [RegularExpression(MomentApiLimits.ClientIdPattern)]
    public string ClientMomentId { get; init; } = string.Empty;

    /// <summary>
    /// When the shutter was pressed, by the device clock. The server records its own receipt time
    /// separately and never substitutes it for this.
    /// </summary>
    [Required]
    public DateTimeOffset CapturedAt { get; init; }

    [Range(-90, 90)]
    public double Latitude { get; init; }

    [Range(-180, 180)]
    public double Longitude { get; init; }

    [Range(0, 100_000)]
    public double AccuracyMeters { get; init; }

    /// <summary>True when the platform reported the fix as coming from a mock provider.</summary>
    public bool IsMocked { get; init; }

    [Required]
    [EnumDataType(typeof(MomentVisibilityDto))]
    public MomentVisibilityDto Visibility { get; init; }

    /// <summary>
    /// The caption, or nothing. A Moment must carry text or a file - never neither - so omitting
    /// both is refused rather than storing an empty occasion.
    /// </summary>
    [StringLength(MomentApiLimits.TextMaxCodeUnits)]
    public string? Text { get; init; }
}

/// <summary>Rewrites a Moment's text, which needs the user to still be at the place.</summary>
/// <remarks>
/// Omitting <see cref="Text"/> is not how text is removed: that is a DELETE, which is allowed from
/// anywhere. Sending blank text here would empty the Moment, which is refused if there is no file,
/// because a Moment with neither is not a Moment.
/// </remarks>
public sealed class EditMomentTextRequest
{
    [StringLength(MomentApiLimits.TextMaxCodeUnits)]
    public string? Text { get; init; }

    /// <summary>
    /// Where the device is now. Required: an edit with no fix is refused rather than permitted,
    /// because a rule that cannot be applied must not pass by default (D-59).
    /// </summary>
    [Required]
    public DeviceFixPayload? CurrentFix { get; init; }
}

/// <summary>Changes who may see a Moment.</summary>
/// <remarks>
/// Deliberately <em>not</em> subject to the still-at-the-place rule, so no fix is sent. Making a
/// Moment private is a privacy decision, and a product that allowed it only within 100 m of where
/// the photo was taken would be telling people to travel to retract something (D-59, I-34).
/// </remarks>
public sealed class ChangeMomentVisibilityRequest
{
    [Required]
    [EnumDataType(typeof(MomentVisibilityDto))]
    public MomentVisibilityDto Visibility { get; init; }
}

/// <summary>A Moment's file, as described to its owner.</summary>
/// <remarks>
/// There is no URL here and no storage key. The bytes are read through an authorised endpoint
/// addressed by the Moment's own identifier (D-53), so there is no path a client could hold on to,
/// share, or walk - and nothing to leak if a response is cached somewhere it should not be.
/// </remarks>
public sealed record MomentMediaResponse(
    MomentMediaKindDto Kind,
    string ContentType,
    long ByteSize,
    double? DurationSeconds,
    MediaUploadTierDto UploadTier,
    DateTimeOffset StoredAt,
    DateTimeOffset UpdatedAt);

/// <summary>One Moment, as its owner sees it.</summary>
/// <remarks>
/// This carries exact coordinates and is owner-only. It is not the shape any other account will
/// ever receive: A-01 makes exact location owner-only, and A-02 requires a published Moment to
/// carry an approximated coordinate instead. That second shape does not exist yet and is not
/// faked here - there is no public surface to serve it to.
/// </remarks>
public sealed record MomentResponse(
    string ClientMomentId,
    DateTimeOffset CapturedAt,
    DateTimeOffset ReceivedAt,
    double Latitude,
    double Longitude,
    double AccuracyMeters,
    bool IsMocked,
    MomentVisibilityDto Visibility,
    string? Text,
    int TextGraphemeLength,
    MomentMediaResponse? Media,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>The owner's Moments, newest capture first.</summary>
public sealed record MomentListResponse(IReadOnlyList<MomentResponse> Moments);

/// <summary>What the next upload at a place would cost, asked before the camera opens.</summary>
/// <remarks>
/// <para>
/// Both verdicts are returned because they differ, and a screen built on only the first would lie:
/// somebody holding five files at a place cannot add a sixth at any price but may always swap one.
/// </para>
/// <para>
/// <see cref="LocationId"/> is null when no anchor is near, which is the ordinary case and means
/// the whole allowance is intact. It is an opaque identifier - the client needs to know only
/// whether two answers are about the same place.
/// </para>
/// </remarks>
public sealed record MomentAllowanceResponse(
    Guid? LocationId,
    MediaUploadVerdictDto NextUpload,
    MediaUploadVerdictDto NextReplacement,
    int FreeUploadsRemaining,
    int StoredMediaCount,
    int CapacityRemaining,
    double RadiusMeters);
