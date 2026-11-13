namespace GoldenMile.Player
{
    /// <summary>
    /// Input an overlay (the minigame hud) has taken from the player for now, so the
    /// same button or mouse motion does not also act in the world. <see cref="Buttons"/>: Attack
    /// (left mouse) and Jump (gamepad south) are ignored; <see cref="Look"/>: the camera does not turn.
    /// Local and owner-side only; whoever sets a flag clears it when done.
    /// </summary>
    public static class InputCapture
    {
        /// <summary>Attack and Jump presses belong to an overlay.</summary>
        public static bool Buttons { get; set; }
        /// <summary>Mouse / right-stick look belongs to an overlay.</summary>
        public static bool Look { get; set; }
    }
}
