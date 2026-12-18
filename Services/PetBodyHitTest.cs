using System;

namespace MaestriniDev.Services;

public enum PetBodyZone
{
    Head,
    RightHand,
    LeftHand,
    Torso,
    RightLeg,
    LeftLeg
}

public static class PetBodyHitTest
{
    public const double HeadMaxY = 0.40;
    public const double TorsoMaxY = 0.74;
    public const double RightHandMaxX = 0.33;
    public const double LeftHandMinX = 0.67;
    public const double LegSplitX = 0.50;

    /// <summary>
    /// Resolves the anatomical body zone of the pet for a point in image coordinates.
    /// Left side of the image corresponds to the panda's right side and vice versa.
    /// </summary>
    public static PetBodyZone? ResolveZone(double x, double y, double width, double height)
    {
        if (width <= 0 || height <= 0 ||
            double.IsNaN(x) || double.IsNaN(y) ||
            double.IsNaN(width) || double.IsNaN(height) ||
            double.IsInfinity(x) || double.IsInfinity(y) ||
            double.IsInfinity(width) || double.IsInfinity(height))
        {
            return null;
        }

        var nx = Math.Clamp(x / width, 0.0, 1.0);
        var ny = Math.Clamp(y / height, 0.0, 1.0);

        if (ny < HeadMaxY)
            return PetBodyZone.Head;

        if (ny >= TorsoMaxY)
            return nx < LegSplitX ? PetBodyZone.RightLeg : PetBodyZone.LeftLeg;

        if (nx < RightHandMaxX)
            return PetBodyZone.RightHand;

        if (nx > LeftHandMinX)
            return PetBodyZone.LeftHand;

        return PetBodyZone.Torso;
    }

    public static string GetZoneActionLabel(PetBodyZone zone) => zone switch
    {
        PetBodyZone.Head => "Cabeça: Cubo de Voz",
        PetBodyZone.RightHand => "Mão direita: Editor de Texto",
        PetBodyZone.LeftHand => "Mão esquerda: Editor de Imagem",
        PetBodyZone.Torso => "Tronco: Print de região",
        PetBodyZone.RightLeg => "Perna direita: Tarefas",
        PetBodyZone.LeftLeg => "Perna esquerda: HTTP",
        _ => string.Empty
    };
}

public sealed class PetDoubleClickTracker
{
    public const double DefaultMaxDistance = 16.0;
    public const double SameZoneMaxDistance = 28.0;

    private DateTime? _lastClickUtc;
    private double _lastX;
    private double _lastY;
    private PetBodyZone? _lastZone;

    public bool RegisterClick(DateTime utcNow, double x, double y, PetBodyZone? zone, int wpfClickCount, TimeSpan window)
    {
        if (wpfClickCount >= 2)
        {
            Reset();
            return true;
        }

        if (_lastClickUtc is { } previous && utcNow >= previous && utcNow - previous <= window)
        {
            var dx = x - _lastX;
            var dy = y - _lastY;
            var distSq = dx * dx + dy * dy;
            var sameZone = zone is not null && zone == _lastZone;

            if (distSq <= DefaultMaxDistance * DefaultMaxDistance ||
                (sameZone && distSq <= SameZoneMaxDistance * SameZoneMaxDistance))
            {
                Reset();
                return true;
            }
        }

        _lastClickUtc = utcNow;
        _lastX = x;
        _lastY = y;
        _lastZone = zone;
        return false;
    }

    public void Reset()
    {
        _lastClickUtc = null;
        _lastZone = null;
    }
}

