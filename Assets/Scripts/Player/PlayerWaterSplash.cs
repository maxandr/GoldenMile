using GoldenMile.Gameplay;
using GoldenMile.Town;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// Visual and audio only, runs on EVERY client (owner and remote copies alike). When this player's position goes
    /// from above the island bar's water to below it inside the basin outline, a splash plays at the water surface:
    /// droplets thrown up, an expanding foam ring, foam patches drifting out and settling, and the "waterSplash" clip of the sound bank, louder with the fall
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

        ParticleSystem drops, ring, foam;
        Material dropInstance, ringInstance, foamInstance;
        AudioSource source;
        static Texture2D dotTexture, ringTexture, foamTexture;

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
            ringMain.startSpeed = 0f; // the default start speed (5 m/s along the emitter's +Z) sent the ring flying off
            ringMain.startColor = new Color(0.9f, 0.97f, 1f, 0.8f);
            var ringSize = ring.sizeOverLifetime;
            ringSize.enabled = true;
            ringSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.12f, 0f, 3.5f), new Keyframe(1f, 1f, 0.15f, 0f)));
            var ringFade = ring.colorOverLifetime;
            ringFade.enabled = true;
            ringFade.color = FadeOut();

            foamInstance = particleMaterial != null ? new Material(particleMaterial) : null;
            if (foamInstance != null) foamInstance.SetTexture("_BaseMap", Foam());
            foam = MakeParticles("WaterSplashFoam", 64, foamInstance, ParticleSystemRenderMode.HorizontalBillboard);
            var foamMain = foam.main;
            foamMain.startSpeed = 0f;
            foamMain.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4.5f);
            foamMain.startSize = new ParticleSystem.MinMaxCurve(0.4f, 0.9f);
            foamMain.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            foamMain.startColor = new Color(0.95f, 0.98f, 1f, 0.75f);
            var foamDrag = foam.limitVelocityOverLifetime;
            foamDrag.enabled = true;
            foamDrag.limit = 0f;
            foamDrag.dampen = 0.04f; // patches drift out and settle
            var foamSize = foam.sizeOverLifetime;
            foamSize.enabled = true;
            foamSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.6f, 0f, 1.5f), new Keyframe(1f, 1.4f, 0.2f, 0f)));
            var foamSpin = foam.rotationOverLifetime;
            foamSpin.enabled = true;
            foamSpin.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            var foamFade = foam.colorOverLifetime;
            foamFade.enabled = true;
            var foamGradient = new Gradient();
            foamGradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
            foamFade.color = new ParticleSystem.MinMaxGradient(foamGradient);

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
            if (foamInstance != null) Destroy(foamInstance);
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
                velocity = Vector3.zero,
                startSize = Mathf.Lerp(1.6f, 3f, strength),
            };
            ring.Emit(ringEmit, 1);

            // Foam: a churned patch where the body went in and clumps drifting out from it.
            var foamEmit = new ParticleSystem.EmitParams
            {
                position = point + Vector3.up * 0.02f,
                velocity = Vector3.zero,
                startSize = Mathf.Lerp(1.1f, 1.8f, strength),
            };
            foam.Emit(foamEmit, 1);
            foamEmit.ResetStartSize();
            int clumps = Mathf.RoundToInt(Mathf.Lerp(8f, 18f, strength));
            for (int i = 0; i < clumps; i++)
            {
                Vector2 dir = Random.insideUnitCircle.normalized;
                float reach = Random.Range(0.1f, Mathf.Lerp(0.5f, 0.9f, strength));
                foamEmit.position = point + new Vector3(dir.x * reach, 0.025f + i * 0.0005f, dir.y * reach);
                float speed = Random.Range(0.25f, Mathf.Lerp(0.6f, 1.2f, strength));
                foamEmit.velocity = new Vector3(dir.x * speed, 0f, dir.y * speed);
                foam.Emit(foamEmit, 1);
            }

            var clip = SoundBank.Instance?.waterSplash;
            if (clip == null || source == null) return;
            source.transform.position = point;
            source.pitch = Random.Range(0.92f, 1.08f) * Mathf.Lerp(1.08f, 0.92f, strength);
            source.PlayOneShot(clip, Mathf.Lerp(0.12f, 0.3f, strength)); // placeholder clip, kept quiet until it is replaced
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

        /// <summary>A lumpy, bubbly white blob with soft edges (shared): a foam patch on the surface.</summary>
        static Texture2D Foam()
        {
            if (foamTexture != null) return foamTexture;
            const int Size = 64;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "WaterSplashFoam" };
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float u = (x + 0.5f) / Size, v = (y + 0.5f) / Size;
                float dx = u * 2f - 1f, dy = v * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float edge = 0.75f + (Mathf.PerlinNoise(u * 4f + 3.1f, v * 4f + 7.3f) - 0.5f) * 0.45f;
                float body = Mathf.Clamp01((edge - d) / 0.2f);
                float bubbles = Mathf.PerlinNoise(u * 9f + 11.7f, v * 9f + 2.9f);
                float holes = Mathf.Clamp01((bubbles - 0.28f) / 0.25f); // dark specks: gaps between bubbles
                pixels[y * Size + x] = new Color32(255, 255, 255, (byte)(body * Mathf.Lerp(0.6f, 1f, holes) * 255f));
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            foamTexture = tex;
            return foamTexture;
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
