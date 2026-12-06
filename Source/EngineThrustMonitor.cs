using System.Collections.Generic;
using UnityEngine;
using KSP.IO;

namespace EngineThrustMonitor
{
    /// <summary>
    /// Semi-transparent, draggable flight-scene window listing all active engines
    /// with their current thrust (kN) and percentage of rated max thrust.
    /// Toggle with Alt+E. Hides together with the stock UI (F2).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class EngineThrustWindow : MonoBehaviour
    {
        private struct EngineRow
        {
            public string Name;
            public float Thrust;   // kN, current
            public float MaxThrust; // kN, rated max of the active engine mode
            public bool Flameout;
        }

        private const int WindowId = 0x45544D31;
        private const float RefreshInterval = 0.2f;
        private const string LockId = "EngineThrustMonitor_CameraLock";

        private Rect windowRect = new Rect(120f, 120f, 360f, 0f);
        private bool visible = true;
        private bool uiHidden;
        private float alpha = 0.6f;

        private Texture2D bgTex;
        private GUIStyle windowStyle, nameStyle, numStyle, headerStyle;

        private readonly List<EngineRow> rows = new List<EngineRow>();
        private float nextRefresh;
        private float totalThrust, totalMax;
        private bool cameraLocked;
        private PluginConfiguration cfg;

        private void Start()
        {
            cfg = PluginConfiguration.CreateForType<EngineThrustWindow>();
            cfg.load();
            windowRect.x = cfg.GetValue("x", 120f);
            windowRect.y = cfg.GetValue("y", 120f);
            alpha = Mathf.Clamp(cfg.GetValue("alpha", 0.6f), 0.1f, 1f);
            visible = cfg.GetValue("visible", true);

            GameEvents.onHideUI.Add(OnHideUI);
            GameEvents.onShowUI.Add(OnShowUI);
        }

        private void OnDestroy()
        {
            GameEvents.onHideUI.Remove(OnHideUI);
            GameEvents.onShowUI.Remove(OnShowUI);
            SetCameraLock(false);

            if (cfg != null)
            {
                cfg.SetValue("x", windowRect.x);
                cfg.SetValue("y", windowRect.y);
                cfg.SetValue("alpha", alpha);
                cfg.SetValue("visible", visible);
                cfg.save();
            }
            if (bgTex != null) Destroy(bgTex);
        }

        private void OnHideUI() { uiHidden = true; }
        private void OnShowUI() { uiHidden = false; }

        private void Update()
        {
            if ((Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) && Input.GetKeyDown(KeyCode.E))
                visible = !visible;

            if (!visible || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + RefreshInterval;
            RefreshEngines();
        }

        private void RefreshEngines()
        {
            rows.Clear();
            totalThrust = 0f;
            totalMax = 0f;

            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !v.loaded) return;

            // ModuleEnginesFX derives from ModuleEngines, so this covers both.
            List<ModuleEngines> engines = v.FindPartModulesImplementing<ModuleEngines>();
            for (int i = 0; i < engines.Count; i++)
            {
                ModuleEngines e = engines[i];
                if (e == null || !e.isEnabled || !e.EngineIgnited) continue;

                string name = (e.part.partInfo != null) ? e.part.partInfo.title : e.part.name;
                rows.Add(new EngineRow
                {
                    Name = name,
                    Thrust = e.finalThrust,
                    MaxThrust = e.maxThrust,
                    Flameout = e.flameout
                });
                totalThrust += e.finalThrust;
                totalMax += e.maxThrust;
            }
            rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        }

        private void EnsureStyles()
        {
            if (bgTex == null)
            {
                bgTex = new Texture2D(1, 1, TextureFormat.ARGB32, false);
                bgTex.hideFlags = HideFlags.HideAndDontSave;
            }
            // Cheap to update every frame (1x1 texture), keeps the opacity slider live.
            bgTex.SetPixel(0, 0, new Color(0.08f, 0.09f, 0.11f, alpha));
            bgTex.Apply();

            if (windowStyle != null) return;

            windowStyle = new GUIStyle(HighLogic.Skin.window);
            windowStyle.normal.background = bgTex;
            windowStyle.onNormal.background = bgTex;
            windowStyle.hover.background = bgTex;
            windowStyle.onHover.background = bgTex;
            windowStyle.focused.background = bgTex;
            windowStyle.onFocused.background = bgTex;
            windowStyle.active.background = bgTex;
            windowStyle.onActive.background = bgTex;

            nameStyle = new GUIStyle(HighLogic.Skin.label) { wordWrap = false, alignment = TextAnchor.MiddleLeft };
            numStyle = new GUIStyle(HighLogic.Skin.label) { wordWrap = false, alignment = TextAnchor.MiddleRight };
            headerStyle = new GUIStyle(nameStyle) { fontStyle = FontStyle.Bold };
        }

        private void OnGUI()
        {
            if (!visible || uiHidden || FlightGlobals.ActiveVessel == null)
            {
                SetCameraLock(false);
                return;
            }

            GUI.skin = HighLogic.Skin;
            EnsureStyles();

            windowRect = GUILayout.Window(WindowId, windowRect, DrawWindow, "Active Engines",
                windowStyle, GUILayout.MinWidth(340f));

            // Keep the window on screen.
            windowRect.x = Mathf.Clamp(windowRect.x, 0f, Mathf.Max(0f, Screen.width - windowRect.width));
            windowRect.y = Mathf.Clamp(windowRect.y, 0f, Mathf.Max(0f, Screen.height - windowRect.height));

            // Stop the camera from zooming/rotating while the pointer is over the window.
            SetCameraLock(windowRect.Contains(Event.current.mousePosition));
        }

        private void DrawWindow(int id)
        {
            if (GUI.Button(new Rect(windowRect.width - 24f, 4f, 20f, 18f), "x"))
                visible = false;

            GUILayout.BeginHorizontal();
            GUILayout.Label("Engine", headerStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label("Thrust", headerStyle, GUILayout.Width(90f));
            GUILayout.Label("% Max", headerStyle, GUILayout.Width(60f));
            GUILayout.EndHorizontal();

            if (rows.Count == 0)
            {
                GUILayout.Label("No active engines", nameStyle);
            }
            else
            {
                for (int i = 0; i < rows.Count; i++)
                    DrawRow(rows[i].Name + (rows[i].Flameout ? " (flameout)" : ""),
                            rows[i].Thrust, rows[i].MaxThrust, rows[i].Flameout, false);

                if (rows.Count > 1)
                    DrawRow("Total", totalThrust, totalMax, false, true);
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Opacity", nameStyle, GUILayout.Width(60f));
            alpha = GUILayout.HorizontalSlider(alpha, 0.1f, 1f, GUILayout.Width(120f));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // Drag by the title bar only, so the slider/buttons stay usable.
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 22f));
        }

        private void DrawRow(string name, float thrust, float max, bool warn, bool bold)
        {
            Color prev = GUI.contentColor;
            if (warn) GUI.contentColor = new Color(1f, 0.6f, 0.2f);

            GUIStyle n = bold ? headerStyle : nameStyle;
            float pct = max > 0f ? thrust / max * 100f : 0f;

            GUILayout.BeginHorizontal();
            GUILayout.Label(name, n, GUILayout.ExpandWidth(true));
            GUILayout.Label(thrust.ToString("F1") + " kN", numStyle, GUILayout.Width(90f));
            GUILayout.Label(pct.ToString("F1") + "%", numStyle, GUILayout.Width(60f));
            GUILayout.EndHorizontal();

            GUI.contentColor = prev;
        }

        private void SetCameraLock(bool on)
        {
            if (on == cameraLocked) return;
            cameraLocked = on;
            if (on) InputLockManager.SetControlLock(ControlTypes.CAMERACONTROLS, LockId);
            else InputLockManager.RemoveControlLock(LockId);
        }
    }
}
