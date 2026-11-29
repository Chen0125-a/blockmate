using DesktopPet.Animation;

namespace DesktopPet.Rendering;

// The host shares animation control, not box-specific pick or physics coordinates.
internal interface ICharacterView : IDesktopView
{
    void SetYaw(float degrees);
    void ApplyNamedPose(CharacterPose pose, double horizontalPixelRemainder);
    void ClearPick();
}
