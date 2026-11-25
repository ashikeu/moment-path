namespace MomentPath.Contracts.Diagnostics;

/// <summary>
/// Minimal proof-of-reachability payload.
/// <para>
/// This exists so that a release APK on a physical device can distinguish "the tunnel and API
/// are reachable and the contract matches" from "something in between returned an HTML error
/// page". <see cref="ServerTime"/> also makes clock skew between device and server visible,
/// which matters for a product where capture timestamps are evidence.
/// </para>
/// </summary>
public sealed record PingResponse(
    string Service,
    string ApiVersion,
    string Environment,
    DateTimeOffset ServerTime);
