using GoldenMile.Gameplay;
using GoldenMile.Town;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// Visual and audio only, runs on EVERY client (owner and remote copies alike). When this player's position goes
    /// from above the island bar's water to below it inside the basin outline, a splash plays at the water surface:
    /// droplets thrown up, an expanding foam ring and the "waterSplash" clip of the sound bank, louder with the fall
    /// speed. Nothing is networked: the transform is already replicated, so every client sees the same crossing
    /// itself. Big position jumps (teleports, respawns) and a short cooldown are ignored.
    /// </summary>
    public class PlayerWaterSplash : MonoBehaviour
    {
        [Tooltip("Particles/Unlit, transparent: the droplets and the ring (copied per player, textures set here).")]
        [SerializeField] Material particleMaterial;

        const float MaxStep = 3f;        // a bigger move in one frame is a teleport, not a fall
        const float Cooldown = 0.5f;
        const float MinSpeed = 1f;       // m/s downwards; slower is wading in, not a splash
        const float LoudSpeed = 9f;
        const int DropletsMin = 14, DropletsMax = 42;

        IslandPlan island;
        Vector3 lastPosition;
        bool hasLast;
        float nextAt;

        ParticleSystem drops, ring;
        Material dropInstance, ringInstance;
        AudioSource source;
        static Texture2D dotTexture, ringTexture;

        void Awake()
        {
            dropInstance = particleMaterial != null ? new Material(particleMaterial) : null;
            ringInstance = particleMaterial != null ? new Material(particleMaterial) : null;
            if (dropInstance != null) dropInstance.SetTexture("_BaseMap", Dot());
            if (ringInstance != null) ringInstance.SetTexture("_BaseMap", Ring());

            drops = MakeParticles("WaterSplashDrops", 120, dropInstance, ParticleSystemRenderMode.Billboard);
            var dropMain = drops.main;
            dropMain.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.95f);
            dropMain.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.09f);
            dropMain.gravityModifier = 1f;
            dropMain.startColor = new Color(0.82f, 0.92f, 1f, 0.9f);
            var dropFade = drops.colorOverLifetime;
            dropFade.enabled = true;
            dropFade.color = FadeOut();

            ring = MakeParticles("WaterSplashRing", 8, ringInstance, ParticleSystemRenderMode.HorizontalBillboard);
            var ringMain = ring.main;
            ringMain.startLifetime = 0.9f;
            ringMain.startSize = 2.2f;
            ringMain.startColor = new Color(0.9f, 0.97f, 1f, 0.8f);
            var ringSize = ring.sizeOverLifetime;
            ringSize.enabled = true;
            ringSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.12f, 0f, 3.5f), new Keyframe(1f, 1f, 0.15f, 0f)));
            var ringFade = ring.colorOverLifetime;
            ringFade.enabled = true;
            ringFade.color = FadeOut();

            var audioObject = new GameObject("WaterSplashAudio");
            audioObject.transform.SetParent(transform, false);
            source = audioObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.minDistance = 2f;
            source.maxDistance = 40f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.dopplerLevel = 0f;
        }

        void OnEnable() => hasLast = false;

        void OnDestroy()
        {
            if (dropInstance != null) Destroy(dropInstance);
            if (ringInstance != null) Destroy(ringInstance);
        }

        void Update()
        {
            TownLayout layout = TownLayout.Current;
            TownPlan plan = layout != null ? layout.Plan : null;
            IslandPlan current = plan != null && plan.HasIsland ? plan.island : null;
            if (current != island)
            {
                island = current;
                hasLast = false;
            }
            if (island == null) return;

            Vector3 pos = transform.position;
            float dt = Time.deltaTime;
            if (hasLast && dt > 0f)
            {
                float water = island.waterLevel;
                bool crossed = lastPosition.y >= water && pos.y < water;
                if (crossed && Time.time >= nextAt && (pos - lastPosition).sqrMagnitude <= MaxStep * MaxStep && island.InPond(pos))
                {
                    float speed = (lastPosition.y - pos.y) / dt;
                    if (speed >= MinSpeed)
                    {
                        float k = Mathf.InverseLerp(lastPosition.y, pos.y, water);
                        Vector3 point = Vector3.Lerp(lastPosition, pos, k);
                        point.y = water;
                        Splash(point, Mathf.InverseLerp(MinSpeed, LoudSpeed, speed));
                        nextAt = Time.time + Cooldown;
                    }
                }
            }
            lastPosition = pos;
            hasLast = true;
        }

        /// <summary>A splash at a point of the water surface; <paramref name="strength"/> 0 (a drop in) to 1 (a hard fall).</summary>
        void Splash(Vector3 point, float strength)
        {
            int count = Mathf.RoundToInt(Mathf.Lerp(DropletsMin, DropletsMax, strength));
            var emit = new ParticleSystem.EmitParams();
            for (int i = 0; i < count; i++)
            {
                Vector2 side = Random.insideUnitCircle * Mathf.Lerp(0.15f, 0.4f, strength);
                emit.position = point + new Vector3(side.x, 0.02f, side.y);
                Vector2 dir = Random.insideUnitCircle;
                emit.velocity = new Vector3(dir.x * 1.4f, Random.Range(2.2f, Mathf.Lerp(3.5f, 6.5f, strength)), dir.y * 1.4f);
                drops.Emit(emit, 1);
            }

            var ringEmit = new ParticleSystem.EmitParams
            {
                position = point + Vector3.up * 0.03f,
                startSize = Mathf.Lerp(1.6f, 3f, strength),
            };
            ring.Emit(ringEmit, 1);

            var clip = SoundBank.Instance?.waterSplash;
            if (clip == null || source == null) return;
            source.transform.position = point;
            source.pitch = Random.Range(0.92f, 1.08f) * Mathf.Lerp(1.08f, 0.92f, strength);
            source.PlayOneShot(clip, Mathf.Lerp(0.45f, 1f, strength));
        }

        ParticleSystem MakeParticles(string objectName, int max, Material material, ParticleSystemRenderMode mode)
        {
            var go = new GameObject(objectName);
            go.SetActive(false); // configure before it can play on awake
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Local;
            main.maxParticles = max;
            var emission = ps.emission;
            emission.enabled = false; // Splash emits by hand
            var shape = ps.shape;
            shape.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = mode;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(true);
            ps.Play();
            return ps;
        }

        static ParticleSystem.MinMaxGradient FadeOut()
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.7f, 0.4f), new GradientAlphaKey(0f, 1f) });
            return new ParticleSystem.MinMaxGradient(gradient);
        }

        /// <summary>A round, soft-edged white dot (shared): a droplet.</summary>
        static Texture2D Dot()
        {
            if (dotTexture != null) return dotTexture;
            dotTexture = Paint("WaterSplashDot", (d) => Mathf.Clamp01((1f - d) / 0.4f));
            return dotTexture;
        }

        /// <summary>A thin, soft-edged white ring (shared): the foam spreading over the surface.</summary>
        static Texture2D Ring()
        {
            if (ringTexture != null) return ringTexture;
            ringTexture = Paint("WaterSplashRing", (d) => Mathf.Clamp01(1f - Mathf.Abs(d - 0.8f) / 0.14f) * Mathf.Clamp01((1f - d) / 0.05f + 0.5f));
            return ringTexture;
        }

        static Texture2D Paint(string textureName, System.Func<float, float> alphaByRadius)
        {
            const int Size = 64;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = textureName };
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float dx = (x + 0.5f) / Size * 2f - 1f, dy = (y + 0.5f) / Size * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                pixels[y * Size + x] = new Color32(255, 255, 255, (byte)(alphaByRadius(d) * 255f));
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }
    }
}
