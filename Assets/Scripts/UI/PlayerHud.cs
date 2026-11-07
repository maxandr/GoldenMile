using GoldenMile.Player;
using UnityEngine;

namespace GoldenMile.UI
{
    /// <summary>
    /// Temporary HUD (IMGUI, like <see cref="SessionMenu"/>): the local player's health,
    /// intoxication and bladder bars in the bottom-left corner, and the prompt of what E would use
    /// (<see cref="PlayerInteractor.Focus"/>). Only reads <see cref="PlayerVitals"/> and
    /// <see cref="PlayerInteractor"/> of <see cref="PlayerNetwork.Local"/>; draws nothing until
    /// the local player has spawned.
    /// </summary>
    public class PlayerHud : MonoBehaviour
    {
        const float BarWidth = 200f, BarHeight = 16f, LabelWidth = 90f, Spacing = 6f, Margin = 12f;

        static readonly Color HealthColor = new(0.85f, 0.2f, 0.2f);
        static readonly Color IntoxicationColor = new(0.95f, 0.65f, 0.15f);
        static readonly Color BladderColor = new(0.95f, 0.9f, 0.25f);
        static readonly Color BackColor = new(0f, 0f, 0f, 0.55f);

        PlayerNetwork owner;
        PlayerVitals vitals;
        PlayerInteractor interactor;
        GUIStyle label, prompt;

        void OnGUI()
        {
            var local = PlayerNetwork.Local;
            if (local == null) return;
            if (local != owner)
            {
                owner = local;
                vitals = local.GetComponent<PlayerVitals>();
                interactor = local.GetComponent<PlayerInteractor>();
            }
            if (vitals == null || !vitals.IsSpawned) return;

            label ??= new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.MiddleLeft, normal = { textColor = Color.white } };

            float scale = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float height = Screen.height / scale;

            float y = height - Margin - 3 * BarHeight - 2 * Spacing;
            Bar(ref y, "Health", vitals.Health, HealthColor);
            Bar(ref y, "Intoxication", vitals.Intoxication, IntoxicationColor);
            Bar(ref y, "Bladder", vitals.Bladder, BladderColor);

            // What E would do, under the centre of the screen.
            var focus = interactor != null ? interactor.Focus : null;
            if (focus != null)
            {
                prompt ??= new GUIStyle(label) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
                float width = Screen.width / scale;
                var r = new Rect(width / 2f - 150f, height * 0.62f, 300f, 28f);
                Fill(r, BackColor);
                GUI.Label(r, "[E]  " + focus.Prompt, prompt);
            }
        }

        void Bar(ref float y, string title, float value, Color color)
        {
            GUI.Label(new Rect(Margin, y, LabelWidth, BarHeight), title, label);
            var back = new Rect(Margin + LabelWidth, y, BarWidth, BarHeight);
            Fill(back, BackColor);
            Fill(new Rect(back.x + 2f, back.y + 2f, (back.width - 4f) * Mathf.Clamp01(value), back.height - 4f), color);
            y += BarHeight + Spacing;
        }

        static void Fill(Rect r, Color c)
        {
            Color prev = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = prev;
        }
    }
}
