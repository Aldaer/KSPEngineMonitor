using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;
using KSP.UI.Screens;

namespace EngineThrustMonitor
{
    /// <summary>
    /// Semi-transparent, draggable flight-scene window listing all active engines
    /// with their current thrust (kN) and percentage of rated max thrust.
    /// Toggle with the stock toolbar button or Alt+E. Hides together with the stock UI (F2).
    /// Window opacity is set in GameData/EngineThrustMonitor/PluginData/settings.cfg.
    /// The "Rebalance Engines" button sets thrust limiters for maximum thrust at zero torque;
    /// "Reset to 100%" puts every engine's limiter back to 100%.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class EngineThrustWindow : MonoBehaviour
    {
        private struct EngineRow
        {
            public string Name;
            public float Thrust;    // kN, current
            public float MaxThrust; // kN, rated max of the active engine mode
            public bool Flameout;
        }

        private const string ModFolderName = "EngineThrustMonitor";
        private const string IconUrl = "EngineThrustMonitor/Textures/icon"; // relative to GameData, no extension
        private const string SettingsNodeName = "EngineThrustMonitor";
        private const int WindowId = 0x45544D31;
        private const float RefreshInterval = 0.2f;
        private const float MinWindowWidth = 260f;
        private const float DefaultOpacity = 0.6f;
        private const float DefaultRebalanceInterval = 3f;
        private const double DefaultTorqueToleranceFactor = 1e-3;
        private const double DefaultReferenceLength = 1.0;
        private const string LockId = "EngineThrustMonitor_CameraLock";

        private Rect windowRect = new Rect(120f, 120f, 0f, 0f);
        private float lastWidth = MinWindowWidth; // width from the previous layout pass (for the close button)
        private bool visible = true;
        private bool uiHidden;
        private float opacity = DefaultOpacity;
        private float rebalanceInterval = DefaultRebalanceInterval;
        private bool autoRebalance;
        private double torqueToleranceFactor = DefaultTorqueToleranceFactor;
        private double referenceLength = DefaultReferenceLength;

        private Texture2D bgTex;
        private Texture2D fallbackIcon;
        private GUIStyle windowStyle, nameStyle, numStyle, headerStyle;

        private readonly List<EngineRow> rows = new List<EngineRow>();
        private float nextRefresh;
        private float totalThrust, totalMax;
        private bool cameraLocked;

        private string settingsPath;
        private ApplicationLauncherButton toolbarButton;

        // Rebalance support
        private bool rebalancePending;
        private bool resetPending;
        private string statusText;
        private float statusUntil;
        private float nextAutoRebalance;
        private static bool warnedNoInitRots;
        // ModuleGimbal.initRots holds each gimbal transform's neutral local rotation.
        // Looked up by reflection so a visibility difference can't break the build.
        private static readonly FieldInfo InitRotsField =
            typeof(ModuleGimbal).GetField("initRots", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        // ------------------------------------------------------------------ lifecycle

        private void Start()
        {
            settingsPath = GetSettingsPath();
            LoadSettings();

            GameEvents.onHideUI.Add(OnHideUI);
            GameEvents.onShowUI.Add(OnShowUI);
            GameEvents.onGUIApplicationLauncherReady.Add(OnLauncherReady);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(OnLauncherDestroyed);

            if (ApplicationLauncher.Ready) AddToolbarButton();
        }

        private void OnDestroy()
        {
            GameEvents.onHideUI.Remove(OnHideUI);
            GameEvents.onShowUI.Remove(OnShowUI);
            GameEvents.onGUIApplicationLauncherReady.Remove(OnLauncherReady);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(OnLauncherDestroyed);

            if (toolbarButton != null && ApplicationLauncher.Instance != null)
                ApplicationLauncher.Instance.RemoveModApplication(toolbarButton);
            toolbarButton = null;

            SetCameraLock(false);
            SaveSettings();

            if (bgTex != null) Destroy(bgTex);
            if (fallbackIcon != null) Destroy(fallbackIcon);
        }

        private void OnHideUI() { uiHidden = true; }
        private void OnShowUI() { uiHidden = false; }

        // ------------------------------------------------------------------ settings

        private static string GetSettingsPath()
        {
            string modDir = null;
            try
            {
                string loc = Assembly.GetExecutingAssembly().Location; // .../GameData/<Mod>/Plugins/X.dll
                if (!string.IsNullOrEmpty(loc))
                {
                    DirectoryInfo plugins = new FileInfo(loc).Directory;
                    if (plugins != null && plugins.Parent != null) modDir = plugins.Parent.FullName;
                }
            }
            catch (Exception) { }

            if (modDir == null)
                modDir = Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"), ModFolderName);

            return Path.Combine(Path.Combine(modDir, "PluginData"), "settings.cfg");
        }

        private void LoadSettings()
        {
            ConfigNode n = null;
            try
            {
                if (File.Exists(settingsPath))
                {
                    ConfigNode root = ConfigNode.Load(settingsPath);
                    if (root != null && root.HasNode(SettingsNodeName)) n = root.GetNode(SettingsNodeName);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[EngineThrustMonitor] Could not read settings: " + e.Message);
            }

            windowRect.x = ReadFloat(n, "x", 120f);
            windowRect.y = ReadFloat(n, "y", 120f);
            opacity = Mathf.Clamp01(ReadFloat(n, "opacity", DefaultOpacity));
            visible = ReadBool(n, "visible", true);
            rebalanceInterval = Mathf.Max(0.1f, ReadFloat(n, "rebalanceInterval", DefaultRebalanceInterval));
            autoRebalance = ReadBool(n, "autoRebalance", false);
            torqueToleranceFactor = ReadDouble(n, "torqueToleranceFactor", DefaultTorqueToleranceFactor);
            referenceLength = ReadDouble(n, "referenceLength", DefaultReferenceLength);
            nextAutoRebalance = autoRebalance ? Time.unscaledTime + rebalanceInterval : 0f;
        }

        private void SaveSettings()
        {
            if (string.IsNullOrEmpty(settingsPath) || !File.Exists(settingsPath)) return;

            try
            {
                ConfigNode root = new ConfigNode();
                ConfigNode n = root.AddNode(SettingsNodeName);
                n.AddValue("opacity", opacity.ToString("0.###", CultureInfo.InvariantCulture));
                n.AddValue("x", windowRect.x.ToString("F0", CultureInfo.InvariantCulture));
                n.AddValue("y", windowRect.y.ToString("F0", CultureInfo.InvariantCulture));
                n.AddValue("visible", visible.ToString());
                n.AddValue("rebalanceInterval", rebalanceInterval.ToString("0.###", CultureInfo.InvariantCulture));
                n.AddValue("autoRebalance", autoRebalance.ToString());
                n.AddValue("torqueToleranceFactor", torqueToleranceFactor.ToString("G", CultureInfo.InvariantCulture));
                n.AddValue("referenceLength", referenceLength.ToString("G", CultureInfo.InvariantCulture));

                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                root.Save(settingsPath, "Engine Thrust Monitor settings. opacity: 0 (invisible) to 1 (opaque). Edit only while not in a flight scene.");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[EngineThrustMonitor] Could not save settings: " + e.Message);
            }
        }

        private static float ReadFloat(ConfigNode n, string key, float def)
        {
            if (n == null || !n.HasValue(key)) return def;
            float v;
            return float.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        private static double ReadDouble(ConfigNode n, string key, double def)
        {
            if (n == null || !n.HasValue(key)) return def;
            double v;
            return double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        private static bool ReadBool(ConfigNode n, string key, bool def)
        {
            if (n == null || !n.HasValue(key)) return def;
            bool v;
            return bool.TryParse(n.GetValue(key), out v) ? v : def;
        }

        // ------------------------------------------------------------------ stock toolbar

        private void OnLauncherReady() { AddToolbarButton(); }
        private void OnLauncherDestroyed() { toolbarButton = null; }

        private void AddToolbarButton()
        {
            if (toolbarButton != null || ApplicationLauncher.Instance == null) return;

            toolbarButton = ApplicationLauncher.Instance.AddModApplication(
                OnToolbarTrue, OnToolbarFalse,
                null, null, null, null,
                ApplicationLauncher.AppScenes.FLIGHT,
                GetIcon());

            // Reflect the current state without firing the callbacks.
            if (visible) toolbarButton.SetTrue(false); else toolbarButton.SetFalse(false);
        }

        private void OnToolbarTrue() { visible = true; }
        private void OnToolbarFalse() { visible = false; }

        private Texture GetIcon()
        {
            Texture2D t = GameDatabase.Instance.GetTexture(IconUrl, false);
            if (t != null) return t;

            Debug.LogWarning("[EngineThrustMonitor] Icon not found at GameData/" + IconUrl + ".png, using a placeholder.");
            fallbackIcon = new Texture2D(38, 38, TextureFormat.ARGB32, false);
            Color c = new Color(1f, 0.6f, 0.15f, 1f);
            for (int y = 0; y < 38; y++)
                for (int x = 0; x < 38; x++)
                    fallbackIcon.SetPixel(x, y, c);
            fallbackIcon.Apply();
            return fallbackIcon;
        }

        /// <summary>Single place that changes visibility and keeps the toolbar button in sync.</summary>
        private void SetVisible(bool value)
        {
            visible = value;
            if (toolbarButton == null) return;
            if (value) toolbarButton.SetTrue(false); else toolbarButton.SetFalse(false);
        }

        // ------------------------------------------------------------------ data

        private void Update()
        {
            if ((Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) && Input.GetKeyDown(KeyCode.E))
                SetVisible(!visible);

            if (statusText != null && Time.unscaledTime > statusUntil) statusText = null;

            // Rebalance runs here rather than inside OnGUI so IMGUI layout stays consistent.
            if (rebalancePending)
            {
                rebalancePending = false;
                RebalanceEngines();
                if (autoRebalance) nextAutoRebalance = Time.unscaledTime + rebalanceInterval;
            }
            if (resetPending)
            {
                resetPending = false;
                ResetLimiters();
            }
            if (autoRebalance && Time.unscaledTime >= nextAutoRebalance)
            {
                RebalanceEngines();
                nextAutoRebalance = Time.unscaledTime + rebalanceInterval;
            }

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

        // ------------------------------------------------------------------ rebalance

        private void SetStatus(string text)
        {
            statusText = text;
            statusUntil = Time.unscaledTime + 8f;
        }

        /// <summary>Sets the thrust limiter of every engine on the active vessel back to 100%.</summary>
        private void ResetLimiters()
        {
            autoRebalance = false;
            nextAutoRebalance = 0f;

            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !v.loaded) return;

            List<ModuleEngines> engines = v.FindPartModulesImplementing<ModuleEngines>();
            int count = 0;
            for (int i = 0; i < engines.Count; i++)
            {
                if (engines[i] == null) continue;
                engines[i].thrustPercentage = 100f;
                count++;
            }

            SetStatus(count == 0 ? "No engines found" : "Limiters reset to 100%");
        }

        /// <summary>
        /// 1) takes the vessel's center of mass, 2) builds each active (non-flamed-out) engine's thrust
        /// vector and application point relative to it, 3) finds limiter coefficients that give the most
        /// thrust with almost-zero net torque, 4) applies them as thrust limiters. Gimbals are treated as neutral.
        /// </summary>
        private void RebalanceEngines()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !v.loaded) return;

            // 1) Center of mass (world space).
            Vector3d com = v.CoM;
            double pressureAtm = v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres;

            // 2) Force (kN) and torque about the CoM (kN*m) of each engine at a 100% limiter.
            var used = new List<ModuleEngines>();
            var forces = new List<double[]>();
            var torques = new List<double[]>();

            List<ModuleEngines> engines = v.FindPartModulesImplementing<ModuleEngines>();
            for (int i = 0; i < engines.Count; i++)
            {
                ModuleEngines e = engines[i];
                if (e == null || !e.isEnabled || !e.EngineIgnited || e.flameout) continue;

                Vector3d f, t;
                if (!TryGetEngineForceAndTorque(e, com, pressureAtm, out f, out t)) continue;

                used.Add(e);
                forces.Add(new[] { f.x, f.y, f.z });
                torques.Add(new[] { t.x, t.y, t.z });
            }

            if (used.Count < 2)
            {
                SetStatus("Need 2+ active engines");
                return;
            }

            // 3) Maximum thrust at zero torque.
            double[] a = ForceOptimizer.MaxForceZeroTorque(
                torques.ToArray(), forces.ToArray(), torqueToleranceFactor, referenceLength);

            double[] full = new double[3], got = new double[3], resid = new double[3];
            for (int i = 0; i < used.Count; i++)
                for (int r = 0; r < 3; r++)
                {
                    full[r] += forces[i][r];
                    got[r] += a[i] * forces[i][r];
                    resid[r] += a[i] * torques[i][r];
                }
            double fullMag = Math.Sqrt(full[0] * full[0] + full[1] * full[1] + full[2] * full[2]);
            double gotMag = Math.Sqrt(got[0] * got[0] + got[1] * got[1] + got[2] * got[2]);
            double residMag = Math.Sqrt(resid[0] * resid[0] + resid[1] * resid[1] + resid[2] * resid[2]);

            if (fullMag <= 0.0 || gotMag < 1e-6 * fullMag)
            {
                // E.g. the engines cannot be balanced at all; don't zero everything out.
                SetStatus("No torque-free solution");
                Debug.Log("[EngineThrustMonitor] Rebalance: no torque-free thrust possible; limiters left unchanged.");
                return;
            }

            // 4) Apply as thrust limiters (percent).
            for (int i = 0; i < used.Count; i++)
            {
                double c = Math.Max(0.0, Math.Min(1.0, a[i]));
                used[i].thrustPercentage = (float)Math.Round(c * 100.0, 2);
            }

            SetStatus(string.Format(CultureInfo.InvariantCulture, "Rebalanced: {0:F0}% of max thrust kept", gotMag / fullMag * 100.0));
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[EngineThrustMonitor] Rebalance: {0} engines, thrust {1:F1} -> {2:F1} kN, residual torque {3:E2} kN*m",
                used.Count, fullMag, gotMag, residMag));
        }

        /// <summary>
        /// Total thrust force (kN) of the engine at a 100% limiter and the torque (kN*m) of its thrust about
        /// the given center of mass. Each thrust transform contributes its share (thrustTransformMultipliers)
        /// along -forward, applied at its position, with any gimbal taken at its neutral pose.
        /// </summary>
        private static bool TryGetEngineForceAndTorque(ModuleEngines e, Vector3d com, double pressureAtm,
                                                       out Vector3d force, out Vector3d torque)
        {
            force = Vector3d.zero;
            torque = Vector3d.zero;

            List<Transform> tfs = e.thrustTransforms;
            if (tfs == null || tfs.Count == 0) return false;

            List<float> mult = e.thrustTransformMultipliers;
            double wSum = 0.0;
            for (int i = 0; i < tfs.Count; i++)
                wSum += (mult != null && i < mult.Count) ? mult[i] : 1.0;
            if (wSum <= 0.0) return false;

            // Thrust available at the current ambient pressure, full throttle, 100% limiter.
            double capacity = e.maxThrust * IspRatio(e, pressureAtm);
            if (capacity <= 0.0) return false;

            for (int i = 0; i < tfs.Count; i++)
            {
                Transform tr = tfs[i];
                if (tr == null) continue;

                double w = ((mult != null && i < mult.Count) ? mult[i] : 1.0) / wSum;

                Vector3 pos;
                Quaternion rot;
                GetNeutralPose(e.part, tr, out pos, out rot);

                Vector3 d = -(rot * Vector3.forward);
                Vector3d fi = new Vector3d(d.x, d.y, d.z) * (capacity * w);
                Vector3d r = new Vector3d(pos.x, pos.y, pos.z) - com;

                force += fi;
                torque += Vector3d.Cross(r, fi);
            }
            return true;
        }

        /// <summary>Thrust fraction at the current pressure relative to vacuum (rocket engines).</summary>
        private static double IspRatio(ModuleEngines e, double pressureAtm)
        {
            if (e.atmosphereCurve == null) return 1.0;
            double vac = e.atmosphereCurve.Evaluate(0f);
            if (vac <= 0.0) return 1.0;
            return Math.Max(0.0, e.atmosphereCurve.Evaluate((float)pressureAtm) / vac);
        }

        /// <summary>
        /// World-space position and rotation a thrust transform would have with its gimbal at neutral.
        /// Falls back to the current pose if the transform is not under a gimbal.
        /// </summary>
        private static void GetNeutralPose(Part part, Transform tr, out Vector3 pos, out Quaternion rot)
        {
            pos = tr.position;
            rot = tr.rotation;

            List<ModuleGimbal> gimbals = part.FindModulesImplementing<ModuleGimbal>();
            for (int g = 0; g < gimbals.Count; g++)
            {
                ModuleGimbal gm = gimbals[g];
                if (gm == null || gm.gimbalTransforms == null) continue;

                for (int k = 0; k < gm.gimbalTransforms.Count; k++)
                {
                    Transform gt = gm.gimbalTransforms[k];
                    if (gt == null || gt.parent == null || !tr.IsChildOf(gt)) continue;

                    Quaternion[] init = (InitRotsField != null) ? InitRotsField.GetValue(gm) as Quaternion[] : null;
                    if (init == null || k >= init.Length)
                    {
                        if (!warnedNoInitRots)
                        {
                            warnedNoInitRots = true;
                            Debug.LogWarning("[EngineThrustMonitor] ModuleGimbal.initRots unavailable; using current gimbal pose.");
                        }
                        return;
                    }

                    // Rotation that takes the gimbal transform from its current pose to neutral,
                    // applied to the thrust transform (which moves with it).
                    Quaternion neutralGt = gt.parent.rotation * init[k];
                    Quaternion delta = neutralGt * Quaternion.Inverse(gt.rotation);
                    rot = delta * tr.rotation;
                    pos = gt.position + delta * (tr.position - gt.position);
                    return;
                }
            }
        }

        // ------------------------------------------------------------------ GUI

        private void EnsureStyles()
        {
            if (windowStyle != null) return;

            bgTex = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            bgTex.hideFlags = HideFlags.HideAndDontSave;
            bgTex.SetPixel(0, 0, new Color(0.08f, 0.09f, 0.11f, opacity));
            bgTex.Apply();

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

            // Zero size every frame so IMGUI re-fits the window to its content
            // (otherwise it grows with the content but never shrinks).
            windowRect.width = 0f;
            windowRect.height = 0f;
            windowRect = GUILayout.Window(WindowId, windowRect, DrawWindow, "Active Engines",
                windowStyle, GUILayout.MinWidth(MinWindowWidth));
            lastWidth = windowRect.width;

            // Keep the window on screen.
            windowRect.x = Mathf.Clamp(windowRect.x, 0f, Mathf.Max(0f, Screen.width - windowRect.width));
            windowRect.y = Mathf.Clamp(windowRect.y, 0f, Mathf.Max(0f, Screen.height - windowRect.height));

            // Stop the camera from zooming/rotating while the pointer is over the window.
            SetCameraLock(windowRect.Contains(Event.current.mousePosition));
        }

        private void DrawWindow(int id)
        {
            if (GUI.Button(new Rect(lastWidth - 24f, 4f, 20f, 18f), "x"))
                SetVisible(false);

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

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Rebalance Engines"))
                rebalancePending = true;
            if (GUILayout.Button("Reset to 100%"))
                resetPending = true;
            GUILayout.EndHorizontal();
            bool previousAutoRebalance = autoRebalance;
            autoRebalance = GUILayout.Toggle(autoRebalance, "Auto Rebalance");
            if (autoRebalance && !previousAutoRebalance)
                nextAutoRebalance = Time.unscaledTime + rebalanceInterval;
            else if (!autoRebalance && previousAutoRebalance)
                nextAutoRebalance = 0f;
            if (statusText != null)
                GUILayout.Label(statusText, nameStyle);

            // Drag by the title bar only.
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
