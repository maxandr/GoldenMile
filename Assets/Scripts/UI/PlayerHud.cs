using GoldenMile.Darts;
using GoldenMile.Gameplay;
using GoldenMile.Items;
using GoldenMile.Player;
using UnityEngine;

namespace GoldenMile.UI
{
    /// <summary>
    /// Temporary HUD (IMGUI, like <see cref="SessionMenu"/>): the local player's health,
    /// intoxication and bladder bars in the bottom-left corner, and the prompt of what E would use
    /// (<see cref="PlayerInteractor.Focus"/>) and, while playing darts, the swaying crosshair, the power
    /// meter and the turn (<see cref="PlayerDarts"/>, <see cref="Dartboard"/>), and the inventory's five
    /// slots at the bottom centre with a crosshair while an item is in the hand (<see cref="PlayerInventory"/>). Only reads <see cref="PlayerVitals"/> and
    /// <see cref="PlayerInteractor"/> of <see cref="PlayerNetwork.Local"/>; draws nothing until
    /// the local player has spawned. Money (<see cref="PlayerWallet"/>) is in the top-right corner.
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
        PlayerDarts darts;
        PlayerInventory inventory;
        PlayerWallet wallet;
        GUIStyle moneyStyle, gainStyle, countStyle;
        int gain;            // the last change of money, shown for a moment under the total
        float gainUntil;
        GUIStyle label, prompt, slotStyle;

        void OnGUI()
        {
            var local = PlayerNetwork.Local;
            if (local == null) return;
            if (local != owner)
            {
                owner = local;
                vitals = local.GetComponent<PlayerVitals>();
                interactor = local.GetComponent<PlayerInteractor>();
                darts = local.GetComponent<PlayerDarts>();
                inventory = local.GetComponent<PlayerInventory>();
                if (wallet != null) wallet.Changed -= OnMoneyChanged;
                wallet = local.GetComponent<PlayerWallet>();
                if (wallet != null) wallet.Changed += OnMoneyChanged;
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

            if (wallet != null && wallet.IsSpawned) DrawMoney(scale);
            DrawJail(scale);

            if (darts != null && darts.IsPlaying) DrawDarts(scale, height);
            else if (inventory != null && inventory.IsSpawned) DrawInventory(scale, height);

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

            // The last GameMessages message, above the prompt, fading out.
            float msgLeft = messageUntil - Time.unscaledTime;
            if (msgLeft > 0f && !string.IsNullOrEmpty(message))
            {
                prompt ??= new GUIStyle(label) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
                float width = Screen.width / scale;
                var r = new Rect(width / 2f - 150f, height * 0.62f - 34f, 300f, 28f);
                float a = Mathf.Clamp01(msgLeft / 0.5f);
                Fill(r, new Color(BackColor.r, BackColor.g, BackColor.b, BackColor.a * a));
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, a);
                GUI.Label(r, message, prompt);
                GUI.color = prev;
            }
        }

        const float MessageShown = 2.5f;
        string message;
        float messageUntil;

        void OnEnable()
        {
            GameMessages.Posted += OnMessage;
            // The fullscreen CRT transition has its own OnGUI so it can draw above everything.
            if (!TryGetComponent<ScreenTransitionOverlay>(out _)) gameObject.AddComponent<ScreenTransitionOverlay>();
        }

        void OnDisable() => GameMessages.Posted -= OnMessage;

        /// <summary>While jailed: the time left at the top centre and how to get out early.</summary>
        void DrawJail(float scale)
        {
            var law = Lawbreakers.OfClient(owner.OwnerClientId);
            if (law == null || !law.IsJailed) return;
            float width = Screen.width / scale;
            prompt ??= new GUIStyle(label) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
            jailStyle ??= new GUIStyle(prompt) { fontSize = 22, fontStyle = FontStyle.Bold, normal = { textColor = JailColor } };
            int secs = Mathf.CeilToInt(Mathf.Max(0f, law.JailSecondsLeft));
            var r = new Rect(width / 2f - 230f, Margin, 460f, 64f);
            Fill(r, BackColor);
            GUI.Label(new Rect(r.x, r.y + 2f, r.width, 34f), $"IN JAIL  {secs / 60}:{secs % 60:00}", jailStyle);
            GUI.Label(new Rect(r.x, r.y + 36f, r.width, 24f), "A friend can bail you out for $100 at any prison window", prompt);
        }

        GUIStyle jailStyle;
        static readonly Color JailColor = new(1f, 0.55f, 0.35f);

        void OnMessage(string text)
        {
            message = text;
            messageUntil = Time.unscaledTime + MessageShown;
        }

        static readonly Color MoneyColor = new(0.55f, 0.95f, 0.45f);
        static readonly Color LossColor = new(1f, 0.45f, 0.4f);
        const float GainShown = 2f;

        void OnMoneyChanged(int previous, int current)
        {
            // Changes close together add up ("+$3" for three cans, not "+$1").
            gain = Time.unscaledTime < gainUntil ? gain + (current - previous) : current - previous;
            gainUntil = Time.unscaledTime + GainShown;
        }

        /// <summary>The local player's money in the top-right corner, and the last change under it for a moment.</summary>
        void DrawMoney(float scale)
        {
            float width = Screen.width / scale;
            moneyStyle ??= new GUIStyle(label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight, normal = { textColor = MoneyColor } };
            gainStyle ??= new GUIStyle(label) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
            var r = new Rect(width - Margin - 150f, Margin, 150f, 36f);
            Fill(r, BackColor);
            GUI.Label(new Rect(r.x, r.y, r.width - 10f, r.height), "$" + wallet.Money, moneyStyle);

            float left = gainUntil - Time.unscaledTime;
            if (left <= 0f || gain == 0) return;
            Color c = gain > 0 ? MoneyColor : LossColor;
            c.a = Mathf.Clamp01(left / 0.5f);
            gainStyle.normal.textColor = c;
            float rise = (1f - left / GainShown) * 10f;
            GUI.Label(new Rect(r.x, r.yMax + 2f - rise, r.width - 10f, 24f), (gain > 0 ? "+$" : "-$") + Mathf.Abs(gain), gainStyle);
        }

        void OnDestroy()
        {
            if (wallet != null) wallet.Changed -= OnMoneyChanged;
        }

        static readonly Color SweetColor = new(0.3f, 0.85f, 0.35f, 0.85f);
        static readonly Color OutlineColor = new(0f, 0f, 0f, 0.8f);

        /// <summary>Darts: crosshair where the aim is now, the power meter, the turn and how to play.</summary>
        void DrawDarts(float scale, float height)
        {
            float width = Screen.width / scale;
            prompt ??= new GUIStyle(label) { fontSize = 16, alignment = TextAnchor.MiddleCenter };

            // Crosshair (screen y is up, GUI y is down).
            Vector2 p = darts.AimScreenPoint / scale;
            float cx = p.x, cy = height - p.y;
            Color cross = darts.CanThrow || darts.Charging ? Color.white : new Color(1f, 1f, 1f, 0.35f);
            const float gap = 4f, len = 9f;
            for (int pass = 0; pass < 2; pass++)
            {
                float o = pass == 0 ? 1f : 0f; // outline first, 1 px wider on every side
                Color c = pass == 0 ? OutlineColor : cross;
                Fill(new Rect(cx - gap - len - o, cy - 1f - o, len + 2 * o, 2f + 2 * o), c);
                Fill(new Rect(cx + gap - o, cy - 1f - o, len + 2 * o, 2f + 2 * o), c);
                Fill(new Rect(cx - 1f - o, cy - gap - len - o, 2f + 2 * o, len + 2 * o), c);
                Fill(new Rect(cx - 1f - o, cy + gap - o, 2f + 2 * o, len + 2 * o), c);
                Fill(new Rect(cx - 1f - o, cy - 1f - o, 2f + 2 * o, 2f + 2 * o), c);
            }

            // Power meter, with the sweet spot (the dart flies to the crosshair) in green.
            if (darts.ShowPower)
            {
                var meter = new Rect(width / 2f - 130f, height * 0.8f, 260f, 16f);
                Fill(meter, BackColor);
                float inner = meter.width - 4f;
                Fill(new Rect(meter.x + 2f + inner * (darts.SweetSpot - 0.04f), meter.y + 2f, inner * 0.08f, meter.height - 4f), SweetColor);
                Fill(new Rect(meter.x + 2f, meter.y + 5f, inner * darts.Power, meter.height - 10f), IntoxicationColor);
                Fill(new Rect(meter.x + 2f + inner * darts.Power - 1.5f, meter.y - 3f, 3f, meter.height + 6f), Color.white);
            }

            // The turn and the board's best.
            Dartboard board = darts.Board;
            var text = new System.Text.StringBuilder("DARTS    ");
            for (int i = 0; i < board.DartsPerTurn; i++)
                text.Append(i < board.DartsThrown ? DartboardLayout.Label(board.DartCode(i)) : "—").Append("   ");
            text.Append("= ").Append(board.TurnTotal);
            if (board.Best > 0)
                text.Append("      Best ").Append(board.Best)
                    .Append(board.BestBy == darts.PlayerId ? " (you)" : PlayerIds.IsBot(board.BestBy) ? $" ({BotNames.Of(PlayerIds.BotNumber(board.BestBy))})" : $" (player {board.BestBy + 1})");
            var top = new Rect(width / 2f - 230f, Margin, 460f, 30f);
            Fill(top, BackColor);
            GUI.Label(top, text.ToString(), prompt);

            var help = new Rect(width / 2f - 230f, height - Margin - 26f, 460f, 26f);
            Fill(help, BackColor);
            GUI.Label(help, "Hold LMB: power, release: throw     [E] Stop playing", prompt);
        }

        static readonly Color SlotColor = new(0f, 0f, 0f, 0.5f);
        static readonly Color SelectedColor = new(1f, 0.85f, 0.35f, 0.95f);

        /// <summary>The five slots (number, item name and colour; the one in the hand framed) and, with an item in the hand, a crosshair and how to use it.</summary>
        void DrawInventory(float scale, float height)
        {
            float width = Screen.width / scale;
            slotStyle ??= new GUIStyle(label) { fontSize = 11, alignment = TextAnchor.LowerCenter, wordWrap = true };
            prompt ??= new GUIStyle(label) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
            const float size = 54f, gap = 6f;
            float total = PlayerInventory.Size * size + (PlayerInventory.Size - 1) * gap;
            float x0 = width / 2f - total / 2f, y = height - Margin - size;
            var db = inventory.Database;
            for (int i = 0; i < PlayerInventory.Size; i++)
            {
                var r = new Rect(x0 + i * (size + gap), y, size, size);
                bool sel = inventory.Selected == i;
                if (sel) Fill(new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f), SelectedColor);
                Fill(r, SlotColor);
                var item = db != null ? db.Get(inventory.SlotItem(i)) : null;
                if (item != null)
                {
                    Fill(new Rect(r.x + size / 2f - 9f, r.y + 8f, 18f, 18f), OutlineColor);
                    Fill(new Rect(r.x + size / 2f - 8f, r.y + 9f, 16f, 16f), item.HudColor);
                    GUI.Label(new Rect(r.x + 1f, r.y, r.width - 2f, r.height - 2f), item.DisplayName, slotStyle);
                    int count = inventory.SlotCount(i);
                    if (count > 1)
                    {
                        countStyle ??= new GUIStyle(label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperRight };
                        GUI.Label(new Rect(r.x, r.y + 1f, r.width - 4f, 16f), "x" + count, countStyle);
                    }
                }
                GUI.Label(new Rect(r.x + 4f, r.y + 1f, 14f, 14f), (i + 1).ToString(), label);
            }

            var current = inventory.Current;
            if (current == null) return;
            // Crosshair: a dot in the centre (throws and swings go where the view points).
            float cx = width / 2f, cy = height / 2f;
            Fill(new Rect(cx - 3f, cy - 3f, 6f, 6f), OutlineColor);
            Fill(new Rect(cx - 2f, cy - 2f, 4f, 4f), Color.white);

            string use = current.Use == ItemUse.Melee ? "LMB: swing" : "LMB: throw";
            var help = new Rect(width / 2f - 160f, y - 32f, 320f, 24f);
            Fill(help, BackColor);
            GUI.Label(help, use + "     [Q] drop     [1-5] switch", prompt);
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
