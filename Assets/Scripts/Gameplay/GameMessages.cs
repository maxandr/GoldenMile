using System;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Short messages for the local player ("Found 2 empty cans"), shown by the HUD for a moment.
    /// Game code posts them on the client they are for (after an RPC from the server); the UI listens
    /// to <see cref="Posted"/>, so gameplay code does not depend on the UI.
    /// </summary>
    public static class GameMessages
    {
        public static event Action<string> Posted;

        public static void Post(string text) => Posted?.Invoke(text);
    }
}
