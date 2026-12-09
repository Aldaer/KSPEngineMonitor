using System;
using System.Globalization;
using UnityEngine;

namespace EngineThrustMonitor
{
    internal class PropertyEditorWindow
    {
        private const int WindowId = 0x45544D32;

        private readonly Action<float, float, double> apply;
        private readonly Action<float> opacityChanged;

        private Rect rect = new Rect(180f, 180f, 0f, 0f);
        private float lastWidth = 320f;
        private float opacity;
        private float rebalanceInterval;
        private double torqueToleranceFactor;
        private string rebalanceIntervalText;
        private string torqueToleranceFactorText;
        private string error;

        public PropertyEditorWindow(
            Action<float, float, double> apply,
            Action<float> opacityChanged)
        {
            this.apply = apply;
            this.opacityChanged = opacityChanged;
        }

        public bool Visible { get; private set; }

        public void Open(float opacity, float rebalanceInterval, double torqueToleranceFactor)
        {
            Visible = true;
            this.opacity = opacity;
            this.rebalanceInterval = rebalanceInterval;
            this.torqueToleranceFactor = torqueToleranceFactor;
            rebalanceIntervalText = rebalanceInterval.ToString("0.###", CultureInfo.InvariantCulture);
            torqueToleranceFactorText =
                torqueToleranceFactor.ToString("G", CultureInfo.InvariantCulture);
            error = null;
        }

        public bool Draw(GUIStyle windowStyle, GUIStyle nameStyle, GUIStyle numberStyle)
        {
            rect.width = 0f;
            rect.height = 0f;
            rect = GUILayout.Window(WindowId, rect,
                id => DrawWindow(id, nameStyle, numberStyle),
                "Engine Thrust Monitor Properties", windowStyle, GUILayout.MinWidth(320f));
            lastWidth = rect.width;

            rect.x = Mathf.Clamp(rect.x, 0f, Mathf.Max(0f, Screen.width - rect.width));
            rect.y = Mathf.Clamp(rect.y, 0f, Mathf.Max(0f, Screen.height - rect.height));
            return rect.Contains(Event.current.mousePosition);
        }

        private void DrawWindow(int id, GUIStyle nameStyle, GUIStyle numberStyle)
        {
            if (GUI.Button(new Rect(lastWidth - 24f, 4f, 20f, 18f), "x"))
                Visible = false;

            GUILayout.Label("opacity", nameStyle);
            float previousOpacity = opacity;
            opacity = GUILayout.HorizontalSlider(opacity, 0f, 1f);
            if (opacity != previousOpacity)
                opacityChanged(opacity);
            GUILayout.Label(opacity.ToString("0.###", CultureInfo.InvariantCulture), numberStyle);

            GUILayout.Label("rebalanceInterval (s)", nameStyle);
            rebalanceIntervalText = GUILayout.TextField(rebalanceIntervalText, 32);

            GUILayout.Label("torqueToleranceFactor", nameStyle);
            torqueToleranceFactorText = GUILayout.TextField(torqueToleranceFactorText, 32);

            if (error != null)
                GUILayout.Label(error, nameStyle);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Apply"))
                Apply();
            if (GUILayout.Button("Close"))
                Visible = false;
            GUILayout.EndHorizontal();

            GUI.DragWindow(new Rect(0f, 0f, 10000f, 22f));
        }

        private void Apply()
        {
            float interval;
            double tolerance;
            if (!TryParseFinite(rebalanceIntervalText, out interval) || interval < 0.1f)
            {
                error = "rebalanceInterval must be at least 0.1 seconds.";
                return;
            }
            if (!TryParseFinite(torqueToleranceFactorText, out tolerance) || tolerance < 0.0)
            {
                error = "torqueToleranceFactor must be zero or greater.";
                return;
            }

            rebalanceInterval = interval;
            torqueToleranceFactor = tolerance;
            error = null;
            apply(opacity, rebalanceInterval, torqueToleranceFactor);
        }

        private static bool TryParseFinite(string text, out float value)
        {
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool TryParseFinite(string text, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
