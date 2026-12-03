using System;
using UnityEngine;

namespace CarExpert.Inspection
{
    /// <summary>Glow colours and strengths per paint condition. Lives on the UV flashlight.</summary>
    [Serializable]
    public class UVInspectionSettings
    {
        [Tooltip("Glow colour of repainted areas (local and full repaint).")]
        [ColorUsage(false, true)] public Color repaintColor = new(0.55f, 0.25f, 1f);
        [Tooltip("Glow colour of body filler (putty). A different hue from repaint so the two are easy to tell apart.")]
        [ColorUsage(false, true)] public Color fillerColor = new(0.6f, 0.95f, 1f);

        [Header("Relative fluorescence (factory paint = 0)")]
        [Min(0)] public float localRepaint = 0.45f;
        [Min(0)] public float fullRepaint = 0.75f;
        [Min(0)] public float bodyFiller = 1.5f;
        [Tooltip("Paint sprayed with the paint gun (CarSurface) counts as a repaint and glows with the repaint colour.")]
        [Min(0)] public float sprayedPaint = 0.75f;
    }
}
