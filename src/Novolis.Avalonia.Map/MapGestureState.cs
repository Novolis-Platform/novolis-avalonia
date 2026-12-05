using Avalonia;
using Avalonia.Input;
using Avalonia.Threading;
using Novolis.IO.Maps;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Map;

internal sealed class MapGestureState
{
    internal readonly Dictionary<int, Point> Contacts = new();
    internal readonly Dictionary<int, IPointer> Pointers = new();
    internal int? PanPointerId;
    internal int? DrawingPointerId;
    internal Point PanOrigin;
    internal bool PanFromTouch;
    internal bool IsPanning;
    internal bool IsPinching;
    internal long LastMoveTicks;
    internal Vector PanVelocity;
    internal double PinchStartDistance;
    internal MapViewport PinchStartViewport;
    internal GeoCoordinate PinchAnchor;
    internal DispatcherTimer? InertiaTimer;
    internal Vector InertiaVelocity;
    internal long LastTapTicks;
    internal Point LastTapPoint;
}