// Nestation New City CC BY-NC 3.0
namespace Content.Server._Nestation.Residents;

/// <summary>
/// Временная неуязвимость и блокировка на время добивающей анимации.
/// Пока компонент есть на сущности, любой урон по ней отменяется.
/// Компонент всегда снимается по жёсткому таймеру Until.
/// </summary>
[RegisterComponent]
public sealed partial class ResidentFinisherComponent : Component
{
    public EntityUid Partner;
    public TimeSpan Until;
}
