using System.Numerics;

namespace Content.Shared._Nestation.Buckle;

[ByRefEvent]
public record struct BuckleOffsetEvent(EntityUid Strap, EntityUid Buckle, Vector2 Offset);
