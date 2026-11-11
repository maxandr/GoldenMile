using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A police officer walking a beat alone: not a <see cref="Townsperson"/> (the TownsfolkDirector neither
    /// spawns nor removes them) and without <see cref="NpcAbduction"/> (the flying saucer leaves them be, like the
    /// patrol grannies). A thin role marker plus the beat: <see cref="NpcWander"/> does the walking (a random
    /// sidewalk spot within the beat, a pause, the next one). Blows are <see cref="NpcHits"/> and HitReaction.
    /// The server is the authority: the NavMeshAgent runs on the server only, clients see NetworkTransform and
    /// NetworkAnimator (Server mode).
    /// </summary>
    [RequireComponent(typeof(NpcWander))]
    public class PolicePatrol : NetworkBehaviour
    {
        [SerializeField] NpcWander wander;

        void Awake()
        {
            if (wander == null) wander = GetComponent<NpcWander>();
        }

        /// <summary>Gives the officer the beat to walk: a circle of <paramref name="beatRadius"/> round <paramref name="beatCentre"/>. Server, before Spawn.</summary>
        public void Assign(Vector3 beatCentre, float beatRadius)
        {
            if (wander == null) wander = GetComponent<NpcWander>();
            wander.Home = beatCentre;
            wander.WanderRadius = beatRadius;
        }
    }
}
