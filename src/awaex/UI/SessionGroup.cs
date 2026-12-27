using Awaex;

namespace awaex.UI;

public sealed record SessionGroup(string Id, string Label, IReadOnlyList<RexWindowInfo> Windows, bool IsCurrent);
