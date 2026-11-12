using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Peeing: hold V (Player/Pee) to empty the bladder where you stand.
    /// The owner asks the server to start and stop (button callbacks, ADR 0002); the server checks there is
    /// something to let out, drains <see cref="PlayerVitals.Relieve"/> while it lasts (vitals are
    /// server-authoritative, ADR 0001) and stops by itself when the bladder is empty. Whether the player is
    /// peeing is a server-write NetworkVariable; from it every client plays the same scene locally: the fly
    /// zips down, the stream (a world-space particle system along the ballistic arc, stronger the fuller the
    /// bladder, wavering the drunker the player is) lands with splashes and leaves a growing
    /// <see cref="PeePuddle"/>, a sigh of relief, then the zip up. The crotch is covered by a flickering
    /// mosaic quad facing the camera the whole time. The owner sets the Animator bool Peeing (the Pee layer
    /// of CharacterSetup, a Mixamo stance; NetworkAnimator replicates it). While peeing the owner stands still
    /// (<see cref="ThirdPersonPlayer.MovementLocked"/>; it can still turn in first person and aim).
    /// Sounds come from <see cref="SoundBank"/>.
    /// </summary>
    public class PlayerPee : NetworkBehaviour
    {
        [SerializeField] InputActionAsset actions;
        [SerializeField] Animator animator;
        [SerializeField] PlayerVitals vitals;
        [SerializeField] ThirdPersonPlayer movement;
        [SerializeField] PlayerKnockdown knockdown;
        [SerializeField] PlayerDrinking drinking;
        [SerializeField] PlayerDarts darts;

        [Header("Materials (PlayerPrefabBuilder)")]
        [Tooltip("Particles/Unlit, transparent: the stream and the splashes.")]
        [SerializeField] Material streamMaterial;
        [Tooltip("Unlit, transparent: the puddle disc.")]
        [SerializeField] Material puddleMaterial;
        [Tooltip("Unlit, opaque: the mosaic (its texture is made at runtime).")]
        [SerializeField] Material censorMaterial;

        [Header("Body")]
        [Tooltip("The crotch relative to the Hips bone, in the player's axes (+Z forward, +Y up).")]
        [SerializeField] Vector3 crotchFromHips = new(0f, -0.09f, 0.13f);
        [Tooltip("Mosaic square side (m).")]
        [SerializeField] float censorSize = 0.2f;
        [Tooltip("Mosaic pulled this far towards the camera from the crotch (m), in front of the hands at the fly.")]
        [SerializeField] float censorLift = 0.11f;

        [Header("Stream")]
        [Tooltip("Bladder drained per second (fraction of the bar): a full bar takes ~1/this seconds.")]
        [SerializeField] float drainPerSecond = 0.07f;
        [Tooltip("Below this the bladder has nothing to give.")]
        [SerializeField] float minBladder = 0.02f;
        [Tooltip("Launch speed (m/s) with a nearly empty / a full bladder.")]
        [SerializeField] Vector2 speedRange = new(1.1f, 3.2f);
        [Tooltip("The stream points this far below the horizontal (degrees).")]
        [SerializeField] float pitchDown = 18f;
        [Tooltip("How far the stream wanders left/right when sober / fully drunk (degrees).")]
        [SerializeField] Vector2 wobbleRange = new(3f, 28f);
        [SerializeField] Color color = new(0.95f, 0.8f, 0.22f, 0.8f);

        // Timings of one session (s): the zip, then the stream; after the stop, the zip up, then the mosaic goes.
        const float StreamDelay = 0.45f, SighDelay = 1.1f, ZipUpDelay = 0.35f, CoverAfter = 0.8f;
        const float StepTime = 0.025f, MaxFlight = 1.6f;

        readonly NetworkVariable<bool> peeing = new();

        InputAction peeAction;
        bool held, lockedMovement, posing;
        static readonly int PeeingId = Animator.StringToHash("Peeing");

        // Every client: the session as seen here.
        float sessionTime, afterTime = float.MaxValue;
        bool sighed, zippedUp = true;
        Transform hips, leftLeg, rightLeg;
        const float HandBlend = 0.35f;

        /// <summary>Every client: in the stance (from the zip down to the zip up).</summary>
        public bool Posing => peeing.Value || afterTime < ZipUpDelay;
        /// <summary>Every client: how far the hands are on their way to the fly (0..1), for PeeHandIK.</summary>
        public float HandWeight { get; private set; }
        /// <summary>The crotch and the pelvis frame (+Z forward), as of the last LateUpdate.</summary>
        public Vector3 Crotch { get; private set; }
        public Quaternion PelvisRotation { get; private set; } = Quaternion.identity;
        ParticleSystem stream, splash;
        AudioSource loopSource, oneShotSource;
        Material streamInstance, puddleInstance;
        GameObject censor;
        Material censorInstance;
        Texture2D mosaic;
        System.Random mosaicRandom;
        float mosaicTimer, splashBudget, wobbleSeed;
        PeePuddle puddle;
        readonly RaycastHit[] hits = new RaycastHit[8];

        static int instances; // seeds the wobble and the mosaic so two players differ

        public bool IsPeeing => peeing.Value;

        void Awake()
        {
            if (animator != null && animator.isHuman)
            {
                hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                leftLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                rightLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            }
            int serial = ++instances;
            wobbleSeed = serial * 13.37f;
            BuildEffects();
        }

        public override void OnNetworkSpawn()
        {
            peeing.OnValueChanged += OnPeeingChanged;
            if (IsOwner && actions != null)
            {
                peeAction = actions.FindActionMap("Player", true).FindAction("Pee", true);
                peeAction.started += OnPeePressed;
                peeAction.canceled += OnPeeReleased;
            }
        }

        public override void OnNetworkDespawn()
        {
            peeing.OnValueChanged -= OnPeeingChanged;
            if (peeAction != null)
            {
                peeAction.started -= OnPeePressed;
                peeAction.canceled -= OnPeeReleased;
                peeAction = null;
            }
            UnlockMovement();
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            if (streamInstance != null) Destroy(streamInstance);
            if (puddleInstance != null) Destroy(puddleInstance);
            if (censorInstance != null) Destroy(censorInstance);
            if (mosaic != null) Destroy(mosaic);
        }

        // ---------------------------------------------------------------- owner input

        bool CanStart =>
            movement != null && movement.enabled && !movement.MovementLocked
            && (knockdown == null || !knockdown.IsKnockedDown)
            && (drinking == null || !drinking.IsDrinking)
            && (darts == null || !darts.IsPlaying);

        void OnPeePressed(InputAction.CallbackContext _)
        {
            held = true;
            if (peeing.Value || !CanStart) return;
            if (vitals != null && vitals.Bladder < minBladder) { GameMessages.Post("Nothing to let out"); return; }
            SetPeeingRpc(true);
        }

        void OnPeeReleased(InputAction.CallbackContext _)
        {
            held = false;
            if (peeing.Value) SetPeeingRpc(false);
        }

        [Rpc(SendTo.Server)]
        void SetPeeingRpc(bool on, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (on && vitals.ServerBladder < minBladder) return;
            peeing.Value = on;
        }

        void OnPeeingChanged(bool previous, bool current)
        {
            if (current)
            {
                sessionTime = 0f;
                afterTime = float.MaxValue;
                sighed = false;
                zippedUp = false;
                puddle = null;
                Play(SoundBank.Instance?.zipDown, 0.8f);
            }
            else
            {
                afterTime = 0f;
                if (IsOwner && held && vitals != null && vitals.Bladder < minBladder) GameMessages.Post("Ahh, much better");
            }
        }

        // ---------------------------------------------------------------- update

        void Update()
        {
            if (!IsSpawned) return;
            float dt = Time.deltaTime;

            if (IsServer && peeing.Value)
            {
                vitals.Relieve(drainPerSecond * dt);
                if (vitals.ServerBladder <= 0f) peeing.Value = false;
            }

            if (IsOwner)
            {
                // Knocked over, grabbed by a beam, ...: stop.
                if (peeing.Value && (movement == null || !movement.enabled || (knockdown != null && knockdown.IsKnockedDown)))
                    SetPeeingRpc(false);
                if (peeing.Value || afterTime < CoverAfter) LockMovement(); else UnlockMovement();
                // The stance (Pee layer, CharacterSetup) until the fly is zipped up; NetworkAnimator replicates it.
                if (animator != null && Posing != posing) { posing = Posing; animator.SetBool(PeeingId, posing); }
            }
            // Every client: the hands go to the fly with the stance (PeeHandIK).
            HandWeight = Mathf.MoveTowards(HandWeight, Posing ? 1f : 0f, dt / HandBlend);

            if (peeing.Value) sessionTime += dt;
            else if (afterTime < float.MaxValue) afterTime += dt;

            if (!peeing.Value && !zippedUp && afterTime >= ZipUpDelay)
            {
                zippedUp = true;
                Play(SoundBank.Instance?.zipUp, 0.8f);
            }
            if (peeing.Value && !sighed && sessionTime >= SighDelay)
            {
                sighed = true;
                if (vitals == null || vitals.Bladder > 0.25f) Play(SoundBank.Instance?.peeSigh, 0.7f);
            }
        }

        void LateUpdate()
        {
            if (!IsSpawned || hips == null) return;
            bool flowing = peeing.Value && sessionTime >= StreamDelay;
            bool covered = peeing.Value || afterTime < CoverAfter;

            // The pelvis frame from the legs, so a stance that turns or tilts the hips carries the crotch along.
            Quaternion pelvis = transform.rotation;
            if (leftLeg != null && rightLeg != null)
            {
                Vector3 right = rightLeg.position - leftLeg.position;
                Vector3 up = Vector3.ProjectOnPlane(hips.position - (leftLeg.position + rightLeg.position) * 0.5f, right);
                if (up.sqrMagnitude < 1e-6f) up = transform.up;
                Vector3 forward = Vector3.Cross(right, up);
                if (forward.sqrMagnitude > 1e-6f) pelvis = Quaternion.LookRotation(forward, up);
            }
            Vector3 crotch = hips.position + pelvis * crotchFromHips;
            Crotch = crotch;
            PelvisRotation = pelvis;
            UpdateCensor(covered, crotch);
            UpdateStream(flowing, crotch);
        }

        void LockMovement()
        {
            if (lockedMovement || movement == null) return;
            movement.MovementLocked = true;
            lockedMovement = true;
        }

        void UnlockMovement()
        {
            if (!lockedMovement) return;
            if (movement != null) movement.MovementLocked = false;
            lockedMovement = false;
        }

        // ---------------------------------------------------------------- stream

        void UpdateStream(bool flowing, Vector3 origin)
        {
            var emission = stream.emission;
            if (!flowing)
            {
                emission.enabled = false;
                if (loopSource.isPlaying) loopSource.Stop();
                return;
            }

            // Strength: full while there is plenty, dying down to a dribble as it runs out.
            float bladder = vitals != null ? vitals.Bladder : 0.5f;
            float strength = Mathf.Clamp01(bladder / 0.25f);
            float speed = Mathf.Lerp(speedRange.x, speedRange.y, Mathf.Sqrt(strength));
            float drunk = vitals != null ? vitals.Intoxication : 0f;
            float wobble = Mathf.Lerp(wobbleRange.x, wobbleRange.y, drunk);
            float t = Time.time;
            float yaw = (Mathf.PerlinNoise(wobbleSeed, t * 0.9f) * 2f - 1f) * wobble;
            float pitch = pitchDown + (Mathf.PerlinNoise(wobbleSeed + 5f, t * 1.3f) * 2f - 1f) * wobble * 0.4f;
            Vector3 facing = Vector3.ProjectOnPlane(PelvisRotation * Vector3.forward, Vector3.up);
            Quaternion heading = facing.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(facing) : transform.rotation;
            Quaternion aim = heading * Quaternion.Euler(pitch, yaw, 0f);
            Vector3 velocity = aim * Vector3.forward * speed;

            stream.transform.SetPositionAndRotation(origin, aim);
            float flight = Trace(origin, velocity, out Vector3 landing, out Vector3 normal, out bool landed);

            var main = stream.main;
            main.startSpeed = speed;
            main.startLifetime = flight;
            emission.enabled = true;
            emission.rateOverTime = Mathf.Lerp(60f, 170f, strength);

            if (landed)
            {
                // Splashes at the landing point, and the puddle there grows.
                splashBudget += Time.deltaTime * Mathf.Lerp(25f, 90f, strength);
                var emit = new ParticleSystem.EmitParams { position = landing + normal * 0.01f, applyShapeToPosition = false };
                while (splashBudget >= 1f)
                {
                    splashBudget -= 1f;
                    Vector3 v = (normal * Random.Range(0.6f, 1.3f) + Random.insideUnitSphere * 0.8f) * Random.Range(0.6f, 1.4f);
                    emit.velocity = v;
                    splash.Emit(emit, 1);
                }
                if (normal.y > 0.6f)
                {
                    if (puddle == null || Vector3.Distance(puddle.transform.position, landing) > 0.35f)
                        puddle = PeePuddle.Create(landing, normal, puddleInstance, new Color(color.r * 0.55f, color.g * 0.5f, color.b * 0.4f, 0.42f));
                    puddle.Feed(Time.deltaTime * strength);
                }
            }

            if (!loopSource.isPlaying) loopSource.Play();
            loopSource.transform.position = landed ? landing : origin;
            loopSource.volume = Mathf.Lerp(0.25f, 0.75f, strength);
            loopSource.pitch = Mathf.Lerp(0.85f, 1.1f, strength);
        }

        /// <summary>Follows the arc from <paramref name="origin"/> until it hits something other than this
        /// player; returns the flight time (the particles live exactly that long).</summary>
        float Trace(Vector3 origin, Vector3 velocity, out Vector3 landing, out Vector3 normal, out bool landed)
        {
            Vector3 g = Physics.gravity, p = origin;
            for (float t = StepTime; t <= MaxFlight; t += StepTime)
            {
                Vector3 next = origin + velocity * t + 0.5f * t * t * g;
                Vector3 step = next - p;
                float length = step.magnitude;
                int count = Physics.RaycastNonAlloc(p, step / length, hits, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue;
                int bestIndex = -1;
                for (int i = 0; i < count; i++)
                {
                    if (hits[i].collider.transform.IsChildOf(transform)) continue;
                    if (hits[i].distance < best) { best = hits[i].distance; bestIndex = i; }
                }
                if (bestIndex >= 0)
                {
                    landing = hits[bestIndex].point;
                    normal = hits[bestIndex].normal;
                    landed = true;
                    return t - StepTime + StepTime * (best / length);
                }
                p = next;
            }
            landing = p;
            normal = Vector3.up;
            landed = false;
            return MaxFlight;
        }

        // ---------------------------------------------------------------- censor

        void UpdateCensor(bool covered, Vector3 crotch)
        {
            if (censor.activeSelf != covered) censor.SetActive(covered);
            if (!covered) return;

            Camera cam = Camera.main;
            Vector3 toCamera = cam != null ? cam.transform.position - crotch : transform.forward;
            if (toCamera.sqrMagnitude < 1e-6f) toCamera = transform.forward;
            Vector3 dir = toCamera.normalized;
            // The quad faces -Z: turn -Z towards the camera.
            censor.transform.SetPositionAndRotation(crotch + dir * censorLift,
                Quaternion.LookRotation(-dir, cam != null ? cam.transform.up : Vector3.up));
            censor.transform.localScale = new Vector3(censorSize, censorSize, 1f);

            mosaicTimer -= Time.deltaTime;
            if (mosaicTimer <= 0f)
            {
                mosaicTimer = 0.11f;
                PaintMosaic();
            }
        }

        void PaintMosaic()
        {
            const int Cells = 6;
            var pixels = new Color32[Cells * Cells];
            for (int i = 0; i < pixels.Length; i++)
            {
                double r = mosaicRandom.NextDouble();
                // Mostly skin tones, some pinker, a few shadows.
                Color c = r < 0.6 ? new Color(0.87f, 0.64f, 0.52f)
                        : r < 0.85 ? new Color(0.9f, 0.52f, 0.52f)
                        : new Color(0.48f, 0.33f, 0.28f);
                float shade = 0.8f + (float)mosaicRandom.NextDouble() * 0.35f;
                pixels[i] = c * shade;
            }
            mosaic.SetPixels32(pixels);
            mosaic.Apply(false);
        }

        // ---------------------------------------------------------------- setup

        void BuildEffects()
        {
            var soft = SoftDot();

            streamInstance = streamMaterial != null ? new Material(streamMaterial) : null;
            if (streamInstance != null) streamInstance.SetTexture("_BaseMap", soft);
            puddleInstance = puddleMaterial != null ? new Material(puddleMaterial) : null;
            if (puddleInstance != null) puddleInstance.SetTexture("_BaseMap", soft);

            stream = MakeParticles("PeeStream", 700, new Vector2(0.016f, 0.026f), 1f);
            var shape = stream.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 1.2f;
            shape.radius = 0.004f;
            var streamRenderer = stream.GetComponent<ParticleSystemRenderer>();
            streamRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            streamRenderer.velocityScale = 0.035f;
            streamRenderer.lengthScale = 1.2f;

            splash = MakeParticles("PeeSplash", 300, new Vector2(0.01f, 0.022f), 1f);
            var splashMain = splash.main;
            splashMain.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.35f);
            // No emission of its own: UpdateStream emits at world positions (world simulation space).

            // Sound: a looping stream at the landing point, one-shots (zips, sigh) at the crotch.
            var loopObject = new GameObject("PeeStreamAudio");
            loopObject.transform.SetParent(transform, false);
            loopSource = MakeSource(loopObject);
            loopSource.clip = SoundBank.Instance?.peeStream;
            loopSource.loop = true;
            oneShotSource = MakeSource(stream.gameObject);

            censor = new GameObject("PeeCensor");
            censor.transform.SetParent(transform, false);
            censor.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            var censorRenderer = censor.AddComponent<MeshRenderer>();
            censorRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            censorRenderer.receiveShadows = false;
            mosaic = new Texture2D(6, 6, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            mosaicRandom = new System.Random(instances * 7919);
            PaintMosaic();
            if (censorMaterial != null)
            {
                censorInstance = new Material(censorMaterial);
                censorInstance.SetTexture("_BaseMap", mosaic);
                censorRenderer.sharedMaterial = censorInstance;
            }
            censor.SetActive(false);
        }

        ParticleSystem MakeParticles(string name, int max, Vector2 size, float gravity)
        {
            var go = new GameObject(name);
            go.SetActive(false); // configure before it can play on awake
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startColor = color;
            main.gravityModifier = gravity;
            main.maxParticles = max;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = streamInstance;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(true);
            ps.Play();
            return ps;
        }

        static AudioSource MakeSource(GameObject go)
        {
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.minDistance = 1.5f;
            source.maxDistance = 25f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.dopplerLevel = 0f;
            return source;
        }

        void Play(AudioClip clip, float volume)
        {
            if (oneShotSource == null || clip == null) return;
            oneShotSource.pitch = Random.Range(0.95f, 1.05f);
            oneShotSource.PlayOneShot(clip, volume);
        }

        static Texture2D softDot;

        /// <summary>A round, soft-edged white dot (shared): droplets and the puddle's edge.</summary>
        static Texture2D SoftDot()
        {
            if (softDot != null) return softDot;
            const int Size = 32;
            softDot = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "PeeSoftDot" };
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float dx = (x + 0.5f) / Size * 2f - 1f, dy = (y + 0.5f) / Size * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                byte a = (byte)(Mathf.Clamp01((1f - d) / 0.35f) * 255f);
                pixels[y * Size + x] = new Color32(255, 255, 255, a);
            }
            softDot.SetPixels32(pixels);
            softDot.Apply(false, true);
            return softDot;
        }
    }
}
