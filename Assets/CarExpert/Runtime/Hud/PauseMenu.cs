using CarExpert.Driving;
using CarExpert.Saving;
using CarExpert.Tools;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Hud
{
    /// <summary>Escape stops the game and opens a small menu: continue, save, a new game, quit.</summary>
    public class PauseMenu : MonoBehaviour
    {
        private readonly PanelFocus _focus = new();
        private bool _wasLocked, _sure;
        private float _timeScale = 1f;
        private GUIStyle _head, _button, _small;

        public bool IsOpen => _focus.IsOpen;

        private void Update()
        {
            var k = Keyboard.current;
            if (k == null || !k.escapeKey.wasPressedThisFrame) return;
            if (IsOpen) { if (_sure) _sure = false; else Close(); }
            // (another window that Escape closes had the mouse, or held the player)
            else if (_wasLocked && !PlayerToolbelt.InputBlocked && !TestDriveSession.IsDriving) Open();
        }

        private void LateUpdate()
        {
            _focus.LateTick();
            _wasLocked = Cursor.lockState == CursorLockMode.Locked;
        }

        private void OnDisable()
        {
            if (IsOpen) Time.timeScale = _timeScale;
            _focus.Drop();
        }

        public void Open()
        {
            if (IsOpen) return;
            _sure = false;
            _timeScale = Time.timeScale;
            Time.timeScale = 0f;
            _focus.Open();
        }

        public void Close()
        {
            if (!IsOpen) return;
            Time.timeScale = _timeScale;
            _focus.Close();
        }

        private void OnGUI()
        {
            if (!IsOpen) return;
            GUI.depth = -20;
            _head ??= PanelLook.Style(24, FontStyle.Bold, TextAnchor.MiddleCenter);
            _button ??= PanelLook.Style(17, FontStyle.Bold, TextAnchor.MiddleCenter);
            _small ??= PanelLook.Style(13, FontStyle.Normal, TextAnchor.MiddleCenter);
            var game = SaveGame.Current;

            PanelLook.Box(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.45f), 0f);
            float scale = PanelLook.Scale;
            var before = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            const float width = 320f, height = 344f;
            var r = new Rect((Screen.width / scale - width) * 0.5f, (Screen.height / scale - height) * 0.5f, width, height);
            PanelLook.Box(r, PanelLook.Panel, 14f);
            PanelLook.Text(new Rect(r.x, r.y + 16f, width, 36f), _sure ? "Start a new game?" : "Paused", _head, Color.white);
            Rect Row(int i) => new(r.x + 34f, r.y + 70f + i * 54f, width - 68f, 44f);
            if (_sure)
            {
                PanelLook.Text(Row(0), "Your money and all your work are gone.", _small, PanelLook.Soft);
                if (PanelLook.Button(Row(1), "Yes, start new", _button, PanelLook.Bad)) { Close(); game.StartNewGame(); }
                else if (PanelLook.Button(Row(2), "No, go back", _button, Color.white)) _sure = false;
            }
            else
            {
                if (PanelLook.Button(Row(0), "Continue", _button, PanelLook.Accent)) Close();
                bool can = game != null && game.CanSave;
                if (PanelLook.Button(Row(1), game != null && game.IsSaving ? "Saving..." : "Save game", _button, Color.white, can && !game.IsSaving)) game.Save();
                if (PanelLook.Button(Row(2), "New game", _button, Color.white, can)) _sure = true;
                if (PanelLook.Button(Row(3), "Save and quit", _button, Color.white)) Quit();
                float ago = game != null ? game.SinceSaved : -1f;
                string saved = !can ? "Saving is off" : ago < 0f ? "Saves by itself every minute" : ago < 60f ? "Saved just now" : $"Saved {Mathf.FloorToInt(ago / 60f)} min ago";
                PanelLook.Text(new Rect(r.x, r.yMax - 46f, width, 24f), saved, _small, PanelLook.Soft);
            }
            GUI.matrix = before;
        }

        private static void Quit()
        {
            // (SaveGame saves when the game closes)
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
