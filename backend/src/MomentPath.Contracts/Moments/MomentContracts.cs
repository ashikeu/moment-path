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

/// <summary>
/// Which way a photograph's stored pixels have to be turned to be shown correctly.
/// </summary>
/// <remarks>
/// <para>
/// <strong>In the contract because the file no longer says it.</strong> Every stored photograph has
/// had its metadata destroyed (M-06), which removes the EXIF orientation tag along with the
/// coordinate it sat next to - so a client that rotated by reading the file would now see every
/// photograph the way the sensor recorded it, which for a phone held upright is on its side.
/// </para>
/// <para>
/// Named for what the client must do rather than for the EXIF value, because "rotate90" is an
/// instruction and "6" is a number from a specification the client has no other reason to know.
/// A client that ignores this field entirely gets a sideways portrait photograph rather than
/// something wrong in a way it cannot see.
/// </para>
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<MediaOrientationDto>))]
public enum MediaOrientationDto
{
    [JsonStringEnumMemberName("normal")]
    Normal = 1,
    [JsonStringEnumMemberName("flipHorizontal")]
    FlipHorizontal = 2,
    [JsonStringEnumMemberName("rotate180")]
    Rotate180 = 3,
    [JsonStringEnumMemberName("flipVertical")]
    FlipVertical = 4,
    [JsonStringEnumMemberName("transpose")]
    Transpose = 5,
    [JsonStringEnumMemberName("rotate90")]
    Rotate90 = 6,
    [JsonStringEnumMemberName("transverse")]
    Transverse = 7,
    [JsonStringEnumMemberName("rotate270")]
    Rotate270 = 8,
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

    /// <summary>
    /// Marks the place this capture belongs to as never-public (D-84, option B).
    /// </summary>
    /// <remarks>
    /// <para>
    /// On the capture form so that a place nothing has ever been captured at can be marked at the
    /// moment it is created - which is the argument option B rests on, since standing at the place
    /// is the one time a user thinks of this. There is no row to address a dedicated call with
    /// until this capture is stored.
    /// </para>
    /// <para>
    /// Applies to the place, not to this Moment, so at an existing place it also makes every
    /// Moment already there private. Sending it with
    /// <see cref="MomentVisibilityDto.Public"/> is refused as the contradiction it is.
    /// </para>
    /// </remarks>
    public bool PlaceNeverPublic { get; init; }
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

/// <summary>Marks the Moment's place never-public, or withdraws that (D-84, option B).</summary>
/// <remarks>
/// <para>
/// <strong>Addressed by a Moment and applied to its place.</strong> A place has no identifier a
/// client may quote - the anchor's is server-generated and never leaves the server - so the route
/// names a Moment the device holds and the server resolves the place behind it. Every other Moment
/// at that place is affected, including ones this device has never seen.
/// </para>
/// <para>
/// No fix is sent, for D-59's reason: this is a privacy control, and a control that worked only
/// within 100 m of a place would tell someone to travel in order to withdraw a disclosure.
/// </para>
/// </remarks>
public sealed class SetPlaceNeverPublicRequest
{
    /// <summary>
    /// True to mark the place never-public, false to withdraw the marking.
    /// </summary>
    /// <remarks>
    /// Required rather than defaulted, so that a body which omits it is refused rather than read
    /// as "withdraw". The two directions of a privacy switch must not share a default.
    /// </remarks>
    [Required]
    public bool? NeverPublic { get; init; }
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
    MediaOrientationDto Orientation,
    DateTimeOffset StoredAt,
    DateTimeOffset UpdatedAt);

/// <summary>What Globe shows of this Moment's place, told to the owner (I-39).</summary>
/// <remarks>
/// <para>
/// <strong>This is the one direction in which disclosing an approximated point discloses
/// nothing.</strong> It was derived from the owner's own coordinate, which they are already being
/// sent in the same response, and it is shown to strangers - so the person with the strongest claim
/// to see it was, until this existed, the only person who could not. A user who cannot see what was
/// published cannot judge whether to publish again.
/// </para>
/// <para>
/// It belongs to the <em>place</em> rather than to the Moment (D-72), so every Moment at one anchor
/// reports the identical point - which is the property that makes clustering safe and is worth the
/// owner being able to see for themselves.
/// </para>
/// <para>
/// <see cref="RadiusMeters"/> is stated rather than left to the client, because the client draws a
/// circle from it. It is the offset disc plus the slack rounding adds, so a circle of this radius
/// around <see cref="Latitude"/> and <see cref="Longitude"/> always contains the real coordinate.
/// </para>
/// <para>
/// <strong>Present whenever the place has ever published, including when nothing there is public
/// any more.</strong> A place acquires its point the first time something at it becomes public and
/// never loses it (D-73), so a Moment that has since been made private still has a published point
/// standing behind it. Reporting it only for currently-public Moments would hide exactly the case a
/// user would most want to know about.
/// </para>
/// </remarks>
public sealed record PublicPointResponse(
    double Latitude,
    double Longitude,
    double RadiusMeters,
    DateTimeOffset PublishedAt);

/// <summary>One Moment, as its owner sees it.</summary>
/// <remarks>
/// <para>
/// This carries exact coordinates and is owner-only. It is not the shape any other account will
/// ever receive: A-01 makes exact location owner-only, and A-02 requires a published Moment to
/// carry an approximated coordinate instead.
/// </para>
/// <para>
/// <see cref="PublicPoint"/> is the exception that proves the rule - it is the approximated shape,
/// carried <em>alongside</em> the exact one rather than instead of it, because the recipient is the
/// owner and the question it answers is "what did you tell everybody else?".
/// </para>
/// <para>
/// <see cref="PlaceNeverPublic"/> is a fact about the <em>place</em>, carried on every Moment at
/// it, exactly as <see cref="PublicPoint"/> is and for the same reason: a device addresses places
/// through the Moments it holds, so a place-level field has nowhere else to ride. It is a sibling
/// of the point rather than a field inside it, because it matters most when there is no point -
/// a place marked before it ever published has one and not the other.
/// </para>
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
    DateTimeOffset UpdatedAt,
    PublicPointResponse? PublicPoint = null,
    bool PlaceNeverPublic = false);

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
