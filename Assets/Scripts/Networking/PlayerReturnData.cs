using System;
using System.Text;
using UnityEngine;

namespace GoldenMile.Networking
{
    /// <summary>What the server keeps of a player who left, to hand back when they return.</summary>
    public sealed class PlayerReturnData
    {
        public Vector3 position;
        public Quaternion rotation;
        public float health, intoxication, bladder;
        public int money;
        /// <summary>The inventory's slots as it packs them.</summary>
        public int[] slots;
        /// <summary>Seconds of the prison sentence left (0 = free), and where and how they walk out.</summary>
        public float jailSecondsLeft;
        public Vector3 releasePosition;
        public float releaseYaw;
    }

    /// <summary>
    /// What a client tells the server when connecting (NetworkConfig.ConnectionData): who it is, so a
    /// returning player is recognised under their new client id, and which town it has loaded.
    /// </summary>
    public static class JoinTicket
    {
        const char Separator = '|';

        public static byte[] Encode(string playerKey, int townSeed) =>
            Encoding.UTF8.GetBytes(townSeed.ToString() + Separator + playerKey);

        public static bool TryDecode(byte[] data, out string playerKey, out int townSeed)
        {
            playerKey = null;
            townSeed = 0;
            if (data == null || data.Length == 0) return false;
            string text;
            try { text = Encoding.UTF8.GetString(data); }
            catch (ArgumentException) { return false; }
            int at = text.IndexOf(Separator);
            if (at <= 0 || !int.TryParse(text.Substring(0, at), out townSeed)) return false;
            playerKey = text.Substring(at + 1);
            return playerKey.Length > 0;
        }
    }
}
