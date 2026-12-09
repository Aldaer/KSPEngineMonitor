using System;
using System.Collections.Generic;
using UnityEngine;

namespace EngineThrustMonitor
{
    internal struct EngineRow
    {
        public string Name;
        public float Thrust;
        public float MaxThrust;
        public bool Flameout;
    }

    internal class EngineThrustMonitorWindow
    {
        private const int WindowId = 0x45544D31;
        private const float MinWindowWidth = 260f;
        private const float DefaultOpacity = 0.6f;

        private readonly Action close;
        private readonly Action rebalance;
        private readonly Action reset;
        private readonly Action<bool> setAutoRebalance;

        private Rect rect = new Rect(120f, 120f, 0f, 0f);
        private float lastWidth = MinWindowWidth;
        private float opacity = DefaultOpacity;
        private Texture2D backgroundTexture;
        private GUIStyle windowStyle, nameStyle, numberStyle, headerStyle;

        public EngineThrustMonitorWindow(
            Action close,
            Action rebalance,
            Action reset,
            Action<bool> setAutoRebalance)
        {
            this.close = close;
            this.rebalance = rebalance;
            this.reset = reset;
            this.setAutoRebalance = setAutoRebalance;
        }

        public float X
        {
            get { return rect.x; }
        }

        public float Y
        {
            get { return rect.y; }
        }

        public GUIStyle WindowStyle
        {
            get { return windowStyle; }
        }

        public GUIStyle NameStyle
        {
            get { return nameStyle; }
        }

        public GUIStyle NumberStyle
        {
            get { return numberStyle; }
        }

        public void SetPosition(float x, float y)
        {
            rect.x = x;
            rect.y = y;
        }

        public void SetOpacity(float value)
        {
            opacity = Mathf.Clamp01(value);
            if (backgroundTexture == null) return;
            backgroundTexture.SetPixel(0, 0, new Color(0.08f, 0.09f, 0.11f, opacity));
            backgroundTexture.Apply();
        }

        public void EnsureStyles()
        {
            if (windowStyle != null) return;

            backgroundTexture = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            backgroundTexture.hideFlags = HideFlags.HideAndDontSave;
            backgroundTexture.SetPixel(0, 0, new Color(0.08f, 0.09f, 0.11f, opacity));
            backgroundTexture.Apply();

            windowStyle = new GUIStyle(HighLogic.Skin.window);
            windowStyle.normal.background = backgroundTexture;
            windowStyle.onNormal.background = backgroundTexture;
            windowStyle.hover.background = backgroundTexture;
            windowStyle.onHover.background = backgroundTexture;
            windowStyle.focused.background = backgroundTexture;
            windowStyle.onFocused.background = backgroundTexture;
            windowStyle.active.background = backgroundTexture;
            windowStyle.onActive.background = backgroundTexture;

            nameStyle = new GUIStyle(HighLogic.Skin.label)
            {
                wordWrap = false,
                alignment = TextAnchor.MiddleLeft
            };
            numberStyle = new GUIStyle(HighLogic.Skin.label)
            {
                wordWrap = false,
                alignment = TextAnchor.MiddleRight
            };
            headerStyle = new GUIStyle(nameStyle) { fontStyle = FontStyle.Bold };
        }

        public bool Draw(
            IList<EngineRow> rows,
            float totalThrust,
            float totalMax,
            bool autoRebalance,
            string statusText)
        {
            rect.width = 0f;
            rect.height = 0f;
            rect = GUILayout.Window(WindowId, rect, id => DrawWindow(
                id, rows, totalThrust, totalMax, autoRebalance, statusText),
                "Active Engines", windowStyle, GUILayout.MinWidth(MinWindowWidth));
            lastWidth = rect.width;

            rect.x = Mathf.Clamp(rect.x, 0f, Mathf.Max(0f, Screen.width - rect.width));
            rect.y = Mathf.Clamp(rect.y, 0f, Mathf.Max(0f, Screen.height - rect.height));
            return rect.Contains(Event.current.mousePosition);
        }

        public void Destroy()
        {
            if (backgroundTexture != null)
                UnityEngine.Object.Destroy(backgroundTexture);
            backgroundTexture = null;
            windowStyle = null;
        }

        private void DrawWindow(
            int id,
            IList<EngineRow> rows,
            float totalThrust,
            float totalMax,
            bool autoRebalance,
            string statusText)
        {
            if (GUI.Button(new Rect(lastWidth - 24f, 4f, 20f, 18f), "x"))
                close();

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
                rebalance();
            if (GUILayout.Button("Reset to 100%"))
                reset();
            GUILayout.EndHorizontal();

            bool updatedAutoRebalance = GUILayout.Toggle(autoRebalance, "Auto Rebalance");
            if (updatedAutoRebalance != autoRebalance)
                setAutoRebalance(updatedAutoRebalance);
            if (statusText != null)
                GUILayout.Label(statusText, nameStyle);

            GUI.DragWindow(new Rect(0f, 0f, 10000f, 22f));
        }

        private void DrawRow(string name, float thrust, float max, bool warn, bool bold)
        {
            Color previous = GUI.contentColor;
            if (warn) GUI.contentColor = new Color(1f, 0.6f, 0.2f);

            GUIStyle rowStyle = bold ? headerStyle : nameStyle;
            float percent = max > 0f ? thrust / max * 100f : 0f;

            GUILayout.BeginHorizontal();
            GUILayout.Label(name, rowStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label(thrust.ToString("F1") + " kN", numberStyle, GUILayout.Width(90f));
            GUILayout.Label(percent.ToString("F1") + "%", numberStyle, GUILayout.Width(60f));
            GUILayout.EndHorizontal();

            GUI.contentColor = previous;
        }
    }
}
