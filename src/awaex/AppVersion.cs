namespace awaex;

/// <summary>
/// Single source of truth for the awaex client version shown in settings,
/// reported to the Rex server during control handshake and included in debug summaries.
///
/// <c>Current</c> is generated at build time from MSBuild <c>$(Version)</c>
/// (see <c>awaex.csproj</c>); CI passes the release git tag via <c>-p:Version</c>.
/// </summary>
public static partial class AppVersion
{
}
