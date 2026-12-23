// Nestation New City CC BY-NC 3.0
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Localization;

namespace Content.Client._Nestation.UndergroundWars;

public sealed class UwMapWindow : DefaultWindow
{
    public UwMapControl Map { get; }

    public UwMapWindow()
    {
        Title = Loc.GetString("uw-map-window-title");
        Map = new UwMapControl();
        Contents.AddChild(Map);
    }
}
