namespace CarExpert.Inspection
{
    /// <summary>Paint state of a body panel, as revealed by the UV flashlight.</summary>
    public enum PaintCondition
    {
        /// <summary>Original paint. No fluorescence.</summary>
        FactoryPaint = 0,

        /// <summary>Only the areas covered by "Repaint" mask regions glow (medium).</summary>
        LocalRepaint = 1,

        /// <summary>The whole panel glows (stronger).</summary>
        FullRepaint = 2,

        /// <summary>Filler mask regions glow strongest; the repaint around them glows too
        /// (whole panel, or only the Repaint regions — see "Filler Repaint Whole Panel").</summary>
        BodyFillerAndRepaint = 3,
    }

    public enum PaintMaskKind
    {
        Repaint = 0,
        BodyFiller = 1,
    }

    public enum PaintMaskShape
    {
        Ellipsoid = 0,
        Box = 1,
    }
}
