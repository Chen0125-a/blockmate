namespace DesktopPet.Input;

internal readonly record struct GrabAnchor(long Id, PartHit Hit, PointerCoordinates PressPoint);

// Value snapshots only: the local surface point survives pointer motion and never
// becomes a body center or a physics constraint merely by being selected.
internal sealed class GrabSession
{
    private long _lastId;
    public GrabAnchor? Current { get; private set; }

    public bool Begin(long gestureId, PartHit hit, PointerCoordinates pressPoint)
    {
        if (Current.HasValue || gestureId <= _lastId) return false;
        _lastId = gestureId;
        Current = new GrabAnchor(gestureId, hit, pressPoint);
        return true;
    }

    public GrabAnchor? End(long expectedId)
    {
        if (Current is not { } anchor || anchor.Id != expectedId) return null;
        Current = null;
        return anchor;
    }
}
