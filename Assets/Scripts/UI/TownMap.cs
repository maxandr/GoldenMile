using GoldenMile.Drinks;
using GoldenMile.Npc;
using GoldenMile.Player;
using GoldenMile.Town;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.UI
{
    /// <summary>
    /// Temporary map (IMGUI, like <see cref="PlayerHud"/>): M (Hud/ToggleMap) opens and closes a
    /// top-down plan of the town, north up, with an icon on every bar, the hospital and the prison, and arrows for the players
    /// (the local one highlighted). Drawn from <see cref="TownLayout.Current"/>'s plan
    /// (<see cref="TownMapTexture"/>), so it follows whatever town is built, baked or generated.
    /// Sits on the NetworkManager (TownSceneBuilder adds it with the icons).
    /// </summary>
    public class TownMap : MonoBehaviour
    {
        [SerializeField] Texture2D barIcon;
        [SerializeField] Texture2D hospitalIcon;
        [SerializeField] Texture2D prisonIcon;
        [Tooltip("Size of the bar icons on the map, in HUD pixels (720p); the hospital and prison ones are larger.")]
        [SerializeField] float iconSize = 34f;

        static readonly Color LocalColor = new(0.3f, 0.85f, 1f);
        static readonly Color OtherColor = new(1f, 1f, 1f, 0.9f);
        static readonly Color BackColor = new(0f, 0f, 0f, 0.7f);

        InputAction toggleAction;   // Hud/ToggleMap (M) of the project-wide actions
        bool open;
        TownLayout layout;
        Texture2D map, arrow, dot;
        // NPC transforms with their dot colours/sizes, refreshed a few times a second (OnGUI runs several times per frame).
        readonly System.Collections.Generic.List<(Transform t, Color color, float size)> npcs = new();
        float npcsAt = -1f;
        GUIStyle title;

        void OnEnable()
        {
            toggleAction = InputSystem.actions?.FindAction("Hud/ToggleMap");
            if (toggleAction == null) return;
            toggleAction.performed += OnToggle;
            toggleAction.Enable();
        }

        void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= OnToggle;
            if (layout != null) layout.Changed -= Invalidate;
        }

        void OnDestroy()
        {
            if (map != null) Destroy(map);
            if (arrow != null) Destroy(arrow);
            if (dot != null) Destroy(dot);
        }

        void OnToggle(InputAction.CallbackContext _) => open = !open;

        void Invalidate()
        {
            if (map != null) Destroy(map);
            map = null;
        }

        void OnGUI()
        {
            if (!open) return;
            var current = TownLayout.Current;
            if (current == null || current.Plan == null || current.Plan.bounds.size.x <= 0f) return;
            if (current != layout)
            {
                if (layout != null) layout.Changed -= Invalidate;
                layout = current;
                layout.Changed += Invalidate;
                Invalidate();
            }
            TownPlan plan = layout.Plan;
            if (map == null) map = TownMapTexture.Render(plan);
            if (arrow == null) arrow = MakeArrow(32);
            if (dot == null) dot = MakeDot(16);

            float scale = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale, height = Screen.height / scale;

            // The map as large as fits, keeping the town's proportions, under a title line.
            float aspect = plan.bounds.size.x / plan.bounds.size.z;
            float mapH = Mathf.Min(height - 90f, (width - 60f) / aspect);
            float mapW = mapH * aspect;
            var rect = new Rect((width - mapW) / 2f, (height - mapH) / 2f + 12f, mapW, mapH);

            Fill(new Rect(rect.x - 10f, rect.y - 34f, rect.width + 20f, rect.height + 44f), BackColor);
            title ??= new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            int bars = 0;
            foreach (var lot in plan.lots) if (lot.kind == LotKind.Bar) bars++;
            GUI.Label(new Rect(rect.x, rect.y - 32f, rect.width, 26f), $"Golden Mile #{plan.seed} — bars: {bars}        [M] close", title);
            GUI.DrawTexture(rect, map);

            Vector2 ToScreen(Vector3 world)
            {
                Vector2 uv = TownMapTexture.Uv(plan, world);
                return new Vector2(rect.x + uv.x * rect.width, rect.yMax - uv.y * rect.height);
            }

            // Bars, the hospital and the prison: the icon over the middle of the building.
            foreach (var lot in plan.lots)
            {
                Texture2D icon = lot.kind switch
                {
                    LotKind.Bar => barIcon,
                    LotKind.Hospital => hospitalIcon,
                    LotKind.Prison => prisonIcon,
                    _ => null,
                };
                if (icon == null) continue;
                float size = lot.IsCivic ? iconSize * 1.3f : iconSize;
                Vector2 p = ToScreen(lot.position - lot.Facing * 10f);
                GUI.DrawTexture(new Rect(p.x - size / 2f, p.y - size / 2f, size, size), icon, ScaleMode.ScaleToFit);
                if (lot.IsIrishPub)
                {
                    // A small green-and-gold badge keeps the familiar bar icon recognizable.
                    var badge = new Rect(p.x + size * 0.18f, p.y + size * 0.12f, size * 0.38f, size * 0.38f);
                    Fill(badge, new Color(0.9f, 0.7f, 0.25f));
                    Fill(new Rect(badge.x + 1f, badge.y + 1f, badge.width - 2f, badge.height - 2f), new Color(0.1f, 0.4f, 0.2f));
                }
            }

            // NPCs: dots under the players' arrows (townsfolk, patrol grannies, bar patrons, bartenders).
            RefreshNpcs();
            foreach (var (t, color, size) in npcs)
            {
                if (t == null) continue;
                Vector2 p = ToScreen(t.position);
                Color prev = GUI.color;
                GUI.color = color;
                GUI.DrawTexture(new Rect(p.x - size / 2f, p.y - size / 2f, size, size), dot);
                GUI.color = prev;
            }

            // Players: arrows pointing where they face; the local one bigger and coloured.
            var local = PlayerNetwork.Local;
            foreach (var player in FindObjectsByType<PlayerNetwork>())
                if (player != local && player.IsSpawned) Arrow(ToScreen(player.transform.position), player.transform.eulerAngles.y, 16f, OtherColor, scale);
            if (local != null) Arrow(ToScreen(local.transform.position), local.transform.eulerAngles.y, 22f, LocalColor, scale);
        }

        void RefreshNpcs()
        {
            if (Time.unscaledTime - npcsAt < 0.25f) return;
            npcsAt = Time.unscaledTime;
            npcs.Clear();
            foreach (var n in FindObjectsByType<Townsperson>()) if (n.IsSpawned) npcs.Add((n.transform, new Color(1f, 0.85f, 0.2f), 7f));
            foreach (var n in FindObjectsByType<GrandmaPatrol>()) if (n.IsSpawned) npcs.Add((n.transform, new Color(1f, 0.25f, 0.25f), 9f));
            foreach (var n in FindObjectsByType<PolicePatrol>()) if (n.IsSpawned) npcs.Add((n.transform, new Color(0.3f, 0.55f, 1f), 8f));
            foreach (var n in FindObjectsByType<Hooligan>()) if (n.IsSpawned) npcs.Add((n.transform, n.IsFleeing ? new Color(0.55f, 0.55f, 0.55f) : new Color(0.75f, 0.3f, 1f), 8f));
            foreach (var n in FindObjectsByType<BarPatron>()) if (n.IsSpawned) npcs.Add((n.transform, new Color(1f, 0.55f, 0.15f), 5f));
            foreach (var n in FindObjectsByType<Bartender>()) if (n.IsSpawned) npcs.Add((n.transform, new Color(0.3f, 0.9f, 0.4f), 7f));
        }

        static Texture2D MakeDot(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "MapDot", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            float r = n / 2f;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                byte a = (byte)(Mathf.Clamp01((r - d) * 1.5f) * 255f);
                px[y * n + x] = d > r * 0.72f ? new Color32(20, 20, 20, a) : new Color32(255, 255, 255, a);
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        void Arrow(Vector2 at, float yaw, float size, Color color, float scale)
        {
            Matrix4x4 saved = GUI.matrix;
            // Yaw is clockwise from +Z (north, up on the map); GUI rotation is clockwise on screen.
            GUIUtility.RotateAroundPivot(yaw, at * scale);
            Color prev = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(new Rect(at.x - size / 2f, at.y - size / 2f, size, size), arrow);
            GUI.color = prev;
            GUI.matrix = saved;
        }

        /// <summary>A white arrowhead pointing up, with a dark outline.</summary>
        static Texture2D MakeArrow(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "MapArrow", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            // Triangle tip at the top centre, base corners at the bottom, notch in the base.
            Vector2 tip = new(n / 2f, n - 1f), left = new(1f, 1f), right = new(n - 2f, 1f), notch = new(n / 2f, n * 0.3f);
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                bool inside = InTriangle(p, tip, left, notch) || InTriangle(p, tip, notch, right);
                bool core = inside && InTriangle(p, Vector2.Lerp(tip, notch, 0.12f), Vector2.Lerp(left, notch, 0.2f), notch)
                            || inside && InTriangle(p, Vector2.Lerp(tip, notch, 0.12f), notch, Vector2.Lerp(right, notch, 0.2f));
                px[y * n + x] = !inside ? new Color32(0, 0, 0, 0) : core ? new Color32(255, 255, 255, 255) : new Color32(20, 20, 20, 255);
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(p, a, b), d2 = Cross(p, b, c), d3 = Cross(p, c, a);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }

        static float Cross(Vector2 p, Vector2 a, Vector2 b) => (a.x - p.x) * (b.y - p.y) - (b.x - p.x) * (a.y - p.y);

        static void Fill(Rect r, Color c)
        {
            Color prev = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = prev;
        }
    }
}
