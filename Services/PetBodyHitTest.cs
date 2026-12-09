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
        PetBodyZone.Head => "Cabeça: Tutor de Violão",
        PetBodyZone.RightHand => "Mão direita: Editor de Texto",
        PetBodyZone.LeftHand => "Mão esquerda: Editor de Imagem",
        PetBodyZone.Torso => "Tronco: Print de região",
        PetBodyZone.RightLeg => "Perna direita: Tarefas",
        PetBodyZone.LeftLeg => "Perna esquerda: HTTP",
        _ => string.Empty
    };
}

