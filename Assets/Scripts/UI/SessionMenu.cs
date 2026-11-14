using System;
using System.Threading.Tasks;
using GoldenMile.Bots;
using GoldenMile.Networking;
using UnityEngine;

namespace GoldenMile.UI
{
    /// <summary>
    /// Temporary main menu (IMGUI) until the game has a real one. Play joins any open game or
    /// hosts a new one (no join code); Solo starts a local game at once, without online services. The AI players row sets how many bots the host keeps (<see cref="BotDirector.Desired"/>). Talks only to <see cref="Connection.Service"/>: no game
    /// logic and no backend calls here. While in a game it shows a Leave button
    /// (press Esc to free the cursor).
    /// </summary>
    public class SessionMenu : MonoBehaviour
    {
        IConnectionService service;
        string status = "";
        bool busy;

        void OnEnable()
        {
            service = Connection.Service;
            service.Disconnected += OnDisconnected;
        }

        void OnDisable() => service.Disconnected -= OnDisconnected;

        void OnDisconnected() => status = "Disconnected from the game.";

        void OnGUI()
        {
            float scale = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

            if (service.IsConnected)
            {
                GUILayout.BeginArea(new Rect(10, 10, 260, 130), GUI.skin.box);
                GUILayout.Label(!service.IsHost ? "In a game" : service.IsSolo ? "Solo game" : "Hosting an open game");
                if (service.IsHost) BotsRow();
                GUI.enabled = !busy;
                if (GUILayout.Button("Leave")) Run(service.LeaveAsync(), "");
                GUI.enabled = true;
                GUILayout.EndArea();
                return;
            }

            float w = 300, h = 200;
            GUILayout.BeginArea(new Rect((Screen.width / scale - w) / 2, (Screen.height / scale - h) / 2, w, h), GUI.skin.box);
            GUILayout.Label("GoldenMile");
            GUI.enabled = !busy;
            if (GUILayout.Button("Play", GUILayout.Height(40))) Run(service.PlayAsync(), "Looking for a game...");
            if (GUILayout.Button("Solo", GUILayout.Height(40))) Run(service.PlaySoloAsync(), "");
            BotsRow();
            GUI.enabled = true;
            GUILayout.Label(status);
            GUILayout.EndArea();
        }

        /// <summary>How many AI players the host keeps (<see cref="BotDirector.Desired"/>; they join when hosting).</summary>
        static void BotsRow()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"AI players: {BotDirector.Desired}", GUILayout.Width(110));
            if (GUILayout.Button("-", GUILayout.Width(36))) BotDirector.Desired--;
            if (GUILayout.Button("+", GUILayout.Width(36))) BotDirector.Desired++;
            GUILayout.EndHorizontal();
        }

        async void Run(Task task, string progress)
        {
            busy = true;
            status = progress;
            try
            {
                await task;
                status = "";
            }
            catch (Exception e)
            {
                status = e is ConnectionException ? e.Message : "Error: " + e.Message;
                Debug.LogException(e);
            }
            finally
            {
                busy = false;
            }
        }
    }
}
