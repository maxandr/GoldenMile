using GoldenMile.Darts;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Playing darts (implements <see cref="IDartThrower"/>). E on a <see cref="Dartboard"/> asks the
    /// server for it; the server hands it over here (<see cref="BeginDarts"/>) and tells the owner,
    /// who steps up to the oche: movement is locked, the view is first person and zoomed in, and a
    /// dart is held in the right hand.
    /// The crosshair is never still: it sways round the centre of the view, slowly when sober and
    /// wide and fast when drunk (<see cref="PlayerVitals.Intoxication"/>). Holding Attack (left
    /// mouse) runs the power meter up and down (faster and shakier when drunk); releasing throws.
    /// At the <see cref="SweetSpot"/> power the dart flies to the crosshair; weaker drops below it,
    /// stronger lands above. A drunk hand also jerks at the release.
    /// The owner sends the throw (origin and velocity) to the server, which flies, scores and shows
    /// it (<see cref="Dartboard.ServerThrow"/>). E again stops playing; a knockdown stops it too.
    /// <see cref="ThirdPersonPlayer"/> and <see cref="PlayerCamera"/> know nothing about darts:
    /// this only sets their generic MovementLocked / ForceFirstPerson / FovScale.
    /// </summary>
    public class PlayerDarts : NetworkBehaviour, IDartThrower
    {
        [SerializeField] InputActionAsset actions;
        [SerializeField] ThirdPersonPlayer movement;
        [SerializeField] PlayerVitals vitals;
        [SerializeField] PlayerKnockdown knockdown;
        [SerializeField] PlayerDrinking drinking;
        [SerializeField] CharacterController controller;
        [SerializeField] NetworkTransform networkTransform;

        [Header("Aim")]
        [Tooltip("How far the crosshair sways (degrees), sober and fully drunk.")]
        [SerializeField] float soberSway = 0.35f, drunkSway = 4.5f;
        [Tooltip("How fast the crosshair sways, sober and fully drunk.")]
        [SerializeField] float soberSwaySpeed = 0.45f, drunkSwaySpeed = 1.2f;
        [Tooltip("Random jerk of the hand at the release when fully drunk (degrees).")]
        [SerializeField] float drunkShake = 1.2f;
        [Tooltip("Field of view multiplier while playing (zoom).")]
        [SerializeField] float zoom = 0.7f;

        [Header("Power")]
        [Tooltip("Seconds for the power meter to fill once, sober.")]
        [SerializeField] float fillTime = 0.9f;
        [Tooltip("How much faster the meter runs when fully drunk (+130%).")]
        [SerializeField] float drunkFillBoost = 1.3f;
        [Tooltip("Random wobble of the meter when fully drunk (fraction of the meter).")]
        [SerializeField] float drunkPowerWobble = 0.12f;
        [Tooltip("The power at which the dart flies exactly to the crosshair.")]
        [SerializeField] float sweetSpot = 0.75f;
        [Tooltip("Dart speed (m/s) at the sweet spot.")]
        [SerializeField] float idealSpeed = 8f;
        [Tooltip("Relative speed change per unit of power away from the sweet spot.")]
        [SerializeField] float powerToSpeed = 0.8f;
        [SerializeField] float throwCooldown = 0.6f;

        [Header("Hand")]
        [Tooltip("Where the held dart is, relative to the camera.")]
        [SerializeField] Vector3 heldOffset = new(0.12f, -0.085f, 0.3f);
        [Tooltip("How far the dart is drawn back at full power (m).")]
        [SerializeField] float pullBack = 0.1f;
        [Tooltip("Where the dart leaves the hand, relative to the camera.")]
        [SerializeField] Vector3 releaseOffset = new(0.14f, -0.07f, 0.45f);

        // The eyes settle a few frames after the teleport (PlayerCamera smooths them): keep looking until then.
        const int LookAtBoardFrames = 30;
        const float LookAtBoardTime = 0.4f;

        InputAction attack, interact;
        Dartboard board;        // owner: the board being played
        Dartboard serverBoard;  // server: the board handed over
        PlayerCamera view;
        Transform heldDart;
        int lookAtBoardFrames;
        float enteredAt, nextThrowAt, swayTime, chargeTime, powerShownUntil;
        Vector2 sway;

        /// <summary>Owner: playing darts now.</summary>
        public bool IsPlaying => board != null;
        public Dartboard Board => board;
        /// <summary>Owner: where the crosshair is (screen pixels, origin bottom-left).</summary>
        public Vector2 AimScreenPoint { get; private set; }
        /// <summary>Owner: Attack is held and the meter is running.</summary>
        public bool Charging { get; private set; }
        /// <summary>Owner: the meter (0..1); after a throw, the power it was thrown with.</summary>
        public float Power { get; private set; }
        /// <summary>Owner: the meter is worth showing (charging, or just thrown).</summary>
        public bool ShowPower => Charging || Time.time < powerShownUntil;
        public float SweetSpot => sweetSpot;
        /// <summary>Owner: a dart can be thrown now (the previous one is gone, the turn not over).</summary>
        public bool CanThrow => board != null && !board.TurnOver && Time.time >= nextThrowAt;

        public bool CanPlayDarts =>
            IsSpawned && board == null && serverBoard == null
            && (knockdown == null || !knockdown.IsKnockedDown)
            && (drinking == null || !drinking.IsDrinking);

        PlayerNetwork net;

        /// <summary>Who throws (<see cref="GoldenMile.Gameplay.PlayerIds"/>): the board's <see cref="Dartboard.Thrower"/>.</summary>
        public ulong PlayerId => net != null ? net.PlayerId : OwnerClientId;

        bool IsBot => net != null && net.IsBot;

        void Awake()
        {
            net = GetComponent<PlayerNetwork>();
            var map = actions.FindActionMap("Player", true);
            attack = map.FindAction("Attack", true);
            interact = map.FindAction("Interact", true);
        }

        public void BeginDarts(Dartboard newBoard)
        {
            if (!IsServer) return;
            serverBoard = newBoard;
            BeginRpc(new NetworkBehaviourReference(newBoard));
        }

        [Rpc(SendTo.Owner)]
        void BeginRpc(NetworkBehaviourReference boardRef)
        {
            if (!boardRef.TryGet(out Dartboard b) || (knockdown != null && knockdown.IsKnockedDown)) { StopRpc(); return; }
            Enter(b);
        }

        void Enter(Dartboard b)
        {
            board = b;
            enteredAt = Time.time;
            lookAtBoardFrames = LookAtBoardFrames;
            nextThrowAt = Time.time + 0.3f;
            Charging = false;
            movement.MovementLocked = true;

            // Step up to the oche, facing the board.
            Vector3 pos = b.Oche != null ? b.Oche.position : transform.position;
            Vector3 toBoard = b.transform.position - pos; toBoard.y = 0f;
            Quaternion rot = toBoard.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toBoard) : transform.rotation;
            bool cc = controller != null && controller.enabled;
            if (controller != null) controller.enabled = false;
            if (networkTransform != null) networkTransform.Teleport(pos, rot, transform.localScale);
            transform.SetPositionAndRotation(pos, rot);
            if (controller != null) controller.enabled = cc;

            // A bot has no camera, held dart or buttons: it throws with ThrowAt and leaves with StopPlaying.
            if (IsBot) return;

            view = Camera.main != null ? Camera.main.GetComponent<PlayerCamera>() : null;
            if (view != null)
            {
                view.ForceFirstPerson = true;
                view.HoldEyes = false;
                view.FovScale = zoom;
                view.SetYaw(rot.eulerAngles.y);
            }

            if (b.DartPrefab != null && view != null)
            {
                var dart = Instantiate(b.DartPrefab, view.transform);
                dart.enabled = false;
                foreach (var r in dart.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                heldDart = dart.transform;
            }

            attack.started += OnAttackStarted;
            attack.canceled += OnAttackCanceled;
            interact.started += OnInteract;
        }

        /// <summary>Owner: back to walking. <paramref name="tellServer"/>: free the board.</summary>
        void Exit(bool tellServer)
        {
            if (board == null) return;
            attack.started -= OnAttackStarted;
            attack.canceled -= OnAttackCanceled;
            interact.started -= OnInteract;
            board = null;
            Charging = false;
            if (movement != null) movement.MovementLocked = false;
            if (view != null) { view.ForceFirstPerson = false; view.HoldEyes = false; view.FovScale = 1f; }
            view = null;
            if (heldDart != null) Destroy(heldDart.gameObject);
            heldDart = null;
            if (tellServer) StopRpc();
        }

        /// <summary>Owner, without input (an AI player): leaves the board.</summary>
        public void StopPlaying() => Exit(true);

        /// <summary>
        /// Owner, without input (an AI player): throws a dart from <paramref name="origin"/> (near the eyes) at
        /// <paramref name="target"/> at the ideal speed; the bot adds its own (drunk) error to the target.
        /// False if no dart can be thrown now.
        /// </summary>
        public bool ThrowAt(Vector3 origin, Vector3 target)
        {
            if (!IsOwner || !CanThrow) return false;
            ThrowRpc(origin, DartFlight.Aim(origin, target, idealSpeed));
            nextThrowAt = Time.time + throwCooldown;
            return true;
        }

        void OnInteract(InputAction.CallbackContext _)
        {
            // The E that started the game may still be dispatching.
            if (Time.time - enteredAt > 0.3f) Exit(true);
        }

        void OnAttackStarted(InputAction.CallbackContext _)
        {
            if (InputCapture.Buttons || !CanThrow || Cursor.lockState != CursorLockMode.Locked) return;
            Charging = true;
            chargeTime = 0f;
        }

        void OnAttackCanceled(InputAction.CallbackContext _)
        {
            if (!Charging) return;
            Charging = false;
            if (CanThrow) Throw();
        }

        void Update()
        {
            if (!IsSpawned) return;
            if (IsServer && serverBoard != null && serverBoard.Thrower != PlayerId) serverBoard = null;
            if (!IsOwner || board == null) return;

            if ((knockdown != null && knockdown.IsKnockedDown)
                || (Time.time - enteredAt > 1.5f && board.Thrower != PlayerId))
            {
                Exit(true);
                return;
            }

            float drunk = vitals != null ? vitals.Intoxication : 0f;
            float dt = Time.deltaTime;

            // The crosshair: a quick small wander plus, when drunk, a slow wide drift.
            swayTime += dt * Mathf.Lerp(soberSwaySpeed, drunkSwaySpeed, drunk);
            float amp = Mathf.Lerp(soberSway, drunkSway, drunk);
            sway = new Vector2(Noise(swayTime, 0.37f), Noise(swayTime, 7.71f)) * amp
                 + new Vector2(Noise(swayTime * 0.3f, 21.3f), Noise(swayTime * 0.3f, 33.9f)) * (amp * 0.6f * drunk);

            if (Charging)
            {
                chargeTime += dt * (1f + drunkFillBoost * drunk) / fillTime;
                float wobble = Noise(Time.time * 5f, 51.7f) * drunkPowerWobble * drunk;
                Power = Mathf.Clamp01(Mathf.PingPong(chargeTime, 1f) + wobble);
            }
        }

        void LateUpdate()
        {
            // Late, with the camera placed (this frame or, depending on the script order, the last).
            if (!IsSpawned || !IsOwner || board == null || view == null) return;
            Transform cam = view.transform;
            Vector3 aim = AimDirection(cam, sway);
            Camera c = view.Camera;
            // Just stepped up: look at the bull from wherever the eyes ended up (the camera sits at
            // the head bone, so its height depends on the character).
            if (lookAtBoardFrames > 0 || Time.time - enteredAt < LookAtBoardTime)
            {
                lookAtBoardFrames--;
                Vector3 d = board.transform.position - cam.position;
                view.SetYaw(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg);
                view.SetPitch(-Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg);
            }
            else if (!view.HoldEyes) view.HoldEyes = true; // settled: from now on only the drunk sway moves the aim
            if (c != null) AimScreenPoint = c.WorldToScreenPoint(cam.position + aim * 5f);

            if (heldDart != null)
            {
                bool show = CanThrow || Charging;
                if (heldDart.gameObject.activeSelf != show) heldDart.gameObject.SetActive(show);
                Vector3 pos = cam.TransformPoint(heldOffset - Vector3.forward * (Charging ? Power * pullBack : 0f));
                heldDart.SetPositionAndRotation(pos, Quaternion.LookRotation(cam.position + aim * 3f - pos, cam.up));
            }
        }

        void Throw()
        {
            Transform cam = view != null ? view.transform : Camera.main.transform;
            float drunk = vitals != null ? vitals.Intoxication : 0f;
            Vector2 shake = Random.insideUnitCircle * (drunkShake * drunk);
            Vector3 dir = AimDirection(cam, sway + shake);

            // What the crosshair is on: the board's plane, or anything nearer.
            var ray = new Ray(cam.position, dir);
            float dist = 20f;
            var facePlane = new Plane(-board.transform.forward, board.transform.position);
            if (facePlane.Raycast(ray, out float enter) && enter < dist) dist = enter;
            var hits = Physics.RaycastAll(ray, dist, ~0, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
                if (!h.collider.transform.IsChildOf(transform) && h.distance < dist) dist = h.distance;
            Vector3 target = ray.GetPoint(dist);

            Vector3 origin = cam.TransformPoint(releaseOffset);
            float speed = Mathf.Max(2f, idealSpeed * (1f + (Power - sweetSpot) * powerToSpeed));
            Vector3 velocity = DartFlight.Aim(origin, target, idealSpeed).normalized * speed;
            ThrowRpc(origin, velocity);

            nextThrowAt = Time.time + throwCooldown;
            powerShownUntil = Time.time + 1.2f;
        }

        static Vector3 AimDirection(Transform cam, Vector2 offsetDegrees) =>
            cam.rotation * Quaternion.Euler(-offsetDegrees.y, offsetDegrees.x, 0f) * Vector3.forward;

        static float Noise(float t, float seed) => (Mathf.PerlinNoise(t, seed) - 0.5f) * 2f;

        [Rpc(SendTo.Server)]
        void ThrowRpc(Vector3 origin, Vector3 velocity, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId || serverBoard == null) return;
            serverBoard.ServerThrow(PlayerId, origin, velocity, transform);
        }

        [Rpc(SendTo.Server)]
        void StopRpc(RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId || serverBoard == null) return;
            serverBoard.ServerStop(PlayerId);
            serverBoard = null;
        }

        public override void OnNetworkDespawn()
        {
            if (IsOwner) Exit(false);
            if (IsServer && serverBoard != null) serverBoard.ServerStop(PlayerId);
            serverBoard = null;
        }
    }
}
