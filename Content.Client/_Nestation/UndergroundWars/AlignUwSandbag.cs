// Nestation New City CC BY-NC 3.0
using Robust.Client.Placement;
using Robust.Client.Placement.Modes;

namespace Content.Client._Nestation.UndergroundWars;

public sealed class AlignUwSandbag : SnapgridCenter
{
    public AlignUwSandbag(PlacementManager pMan) : base(pMan)
    {
    }

    public override bool RangeRequired => true;
}
