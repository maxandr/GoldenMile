using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// The NavMesh area of the sidewalks and zebra crossings (NpcSpawner marks it from the town plan,
    /// "Sidewalk" in Project Settings > Navigation). Whoever walks with <see cref="Mask"/> stays on it:
    /// no roads, no yards, no going indoors. A higher index than Walkable, so the mark wins over it.
    /// </summary>
    public static class Pedestrians
    {
        public const int Area = 3;
        public const int Mask = 1 << Area;

        public static NavMeshQueryFilter Filter(int agentType = 0) => new() { agentTypeID = agentType, areaMask = Mask };
    }
}
