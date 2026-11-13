using System;
using GoldenMile.Minigames;
using GoldenMile.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.UI
{
    /// <summary>
    /// Temporary IMGUI host of the one-button minigames on the left of the screen.
    /// Minigame/NextMinigame (K) cycles: first game → second → … → closed → first; each open starts
    /// a fresh seeded round. Minigame/Hit (F, gamepad right shoulder) presses. The hud ticks the
    /// game, shows the key or the result in the centre and the game's name under the widget; a
    /// <see cref="MinigameView"/> draws the game itself. While drunk it swims, breathes and doubles
    /// exactly like the world under it (<see cref="DrunkVision.WarpScreenPoint"/>), since IMGUI is
    /// drawn after the drunk screen pass. Purely local and not tied to anything yet:
    /// <see cref="Finished"/> reports the result. Creates itself on start, so no scene needs it.
    /// </summary>
    public class MinigameHud : MonoBehaviour
    {
        /// <summary>Raised when a round ends: true = won.</summary>
        public static event Action<bool> Finished;

        /// <summary>The games K cycles through, in order; each makes a fresh round from a seed.</summary>
        static readonly Func<int, MinigameView>[] Games =
        {
            seed => new TimingRingsView(new TimingRings(seed)),
            seed => new DredgeRingView(new DredgeRing(seed)),
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject(nameof(MinigameHud)) { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<MinigameHud>();
        }

        const float ResultShown = 1.5f;     // seconds the result stays before the widget closes
        const float MaxStep = 0.05f;        // longest frame a game advances by, seconds

        MinigameView view;
        int slot = -1;                      // index in Games of the open (or last) game
        float closeAt;
        float flashUntil;
        GUIStyle keyStyle, resultStyle, titleStyle;

        InputAction nextAction, hitAction;

        IMinigame Game => view?.Game;

        void OnEnable()
        {
            nextAction = InputSystem.actions?.FindAction("Minigame/NextMinigame");
            hitAction = InputSystem.actions?.FindAction("Minigame/Hit");
            if (nextAction != null) { nextAction.performed += OnNext; nextAction.Enable(); }
            if (hitAction != null) { hitAction.performed += OnHit; hitAction.Enable(); }
        }

        void OnDisable()
        {
            if (nextAction != null) nextAction.performed -= OnNext;
            if (hitAction != null) hitAction.performed -= OnHit;
        }

        void OnDestroy() => Close();

        void OnNext(InputAction.CallbackContext _)
        {
            Close();
            slot++;
            if (slot >= Games.Length) { slot = -1; return; }   // the closed step of the cycle
            view = Games[slot](Environment.TickCount);
        }

        void Close()
        {
            view?.Dispose();
            view = null;
        }

        void OnHit(InputAction.CallbackContext _)
        {
            if (Game == null || Game.State != MinigameOutcome.Playing) return;
            if (Game.Press()) flashUntil = Time.unscaledTime + 0.15f;
            if (Game.State != MinigameOutcome.Playing) End();
        }

        void Update()
        {
            if (Game == null) return;
            if (Game.State == MinigameOutcome.Playing)
            {
                // Capped so a hitch never jumps a game past a zone or a whole lap.
                Game.Tick(Mathf.Min(Time.unscaledDeltaTime, MaxStep));
                if (Game.State != MinigameOutcome.Playing) End();
            }
            else if (Time.unscaledTime >= closeAt) Close();
        }

        void End()
        {
            closeAt = Time.unscaledTime + ResultShown;
            Finished?.Invoke(Game.State == MinigameOutcome.Won);
        }

        void OnGUI()
        {
            if (view == null) return;
            keyStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            resultStyle ??= new GUIStyle(keyStyle) { fontSize = 18 };
            titleStyle ??= new GUIStyle(keyStyle) { fontSize = 12, fontStyle = FontStyle.Normal };

            float ui = Mathf.Max(1f, Screen.height / 720f);
            var centre = new Vector2(Screen.width * 0.04f + MinigameView.Size * 0.5f * ui + 20f * ui, Screen.height * 0.45f);

            var drunk = DrunkVision.Instance;
            float doubleAmount = drunk != null ? drunk.DoubleAmount : 0f;
            float zoom = drunk != null ? drunk.ScreenScale : 1f;
            Matrix4x4 saved = GUI.matrix;
            Color savedColor = GUI.color;

            // Double vision as the shader blends it: centre (1 - a) + each copy a / 2. Each copy
            // lands mostly on the world, not on another copy, so its weight is its alpha over it.
            Vector2 at = drunk != null ? drunk.WarpScreenPoint(centre, 0) : centre;
            if (doubleAmount < 0.999f) DrawCopy(at, ui * zoom, 1f - doubleAmount);
            if (doubleAmount > 0.001f)
            {
                DrawCopy(drunk.WarpScreenPoint(centre, -1), ui * zoom, 0.5f * doubleAmount);
                DrawCopy(drunk.WarpScreenPoint(centre, 1), ui * zoom, 0.5f * doubleAmount);
            }

            GUI.matrix = saved;
            GUI.color = savedColor;
        }

        /// <summary>Draws the whole widget centred on <paramref name="at"/> (screen pixels).</summary>
        void DrawCopy(Vector2 at, float scale, float alpha)
        {
            GUI.matrix = Matrix4x4.TRS(new Vector3(at.x, at.y, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));
            GUI.color = new Color(1f, 1f, 1f, alpha);
            float r = MinigameView.Size * 0.5f;

            view.Draw(r);

            // Centre: the key to press, or the result.
            var state = Game.State;
            string text = state switch
            {
                MinigameOutcome.Won => "OK!",
                MinigameOutcome.Lost => "MISS",
                _ => "F",
            };
            var style = state == MinigameOutcome.Playing ? keyStyle : resultStyle;
            Color textColor = state == MinigameOutcome.Lost ? MinigameView.LostColor
                : state == MinigameOutcome.Won || Time.unscaledTime < flashUntil ? MinigameView.HitColor : Color.white;
            style.normal.textColor = new Color(textColor.r, textColor.g, textColor.b, alpha);
            GUI.Label(new Rect(-40f, -20f, 80f, 40f), text, style);

            titleStyle.normal.textColor = new Color(1f, 1f, 1f, 0.7f * alpha);
            GUI.Label(new Rect(-100f, r + 14f, 200f, 20f), $"{view.Title}  (K: next)", titleStyle);
            GUI.Label(new Rect(-100f, r + 30f, 200f, 20f), view.Hint, titleStyle);
        }
    }
}
