using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Local visual (every client plays it itself after an RPC): a character switches off like an old CRT TV —
    /// the body squashes to a bright horizontal line round its middle, the line shrinks to a glowing dot, the dot
    /// fades — or switches on again (the reverse). Used for police arrests (officer and player vanish together)
    /// and for the player reappearing in the prison yard or on release.
    /// Works on the visual model only (the Animator's transform under the root): the root, which carries the
    /// CharacterController and NetworkTransform, is never scaled. The work is done by a hidden
    /// <c>CrtEffectRunner</c> added to the root; it restores the exact original scale, position, materials and
    /// renderer state when the character is back, and cleans up if the character is destroyed.
    /// </summary>
    public static class CrtEffect
    {
        /// <summary>Default length of one transition, seconds.</summary>
        public const float Duration = 0.8f;

        /// <summary>Switches <paramref name="root"/>'s character off; it stays hidden until <see cref="Appear"/>.</summary>
        public static void Vanish(Transform root, float duration = Duration) => Run(root, true, duration);

        /// <summary>Switches <paramref name="root"/>'s character on again (also shows it if it was hidden).</summary>
        public static void Appear(Transform root, float duration = Duration, bool silent = false) => Run(root, false, duration, silent);

        static void Run(Transform root, bool vanish, float duration, bool silent = false)
        {
            if (root == null) return;
            if (!root.TryGetComponent(out CrtEffectRunner runner)) runner = root.gameObject.AddComponent<CrtEffectRunner>();
            runner.Go(vanish, duration, silent);
        }
    }
}
