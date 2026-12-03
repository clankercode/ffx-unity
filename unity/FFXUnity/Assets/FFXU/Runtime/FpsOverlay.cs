using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    public sealed class FpsOverlay : MonoBehaviour
    {
        private readonly float[] frameTimesMs = new float[120];
        private readonly Queue<double> recentFrames = new Queue<double>(256);
        private int next, count;
        private double sampleStart;
        private string text = "Measuring frame times…";
        private bool visible = true;

        private void Update()
        {
            if (Keyboard.current?.f3Key.wasPressedThisFrame == true)
                visible = !visible;

            float seconds = Time.unscaledDeltaTime;
            float ms = seconds * 1000;
            frameTimesMs[next] = ms;
            next = (next + 1) % frameTimesMs.Length;
            count = Mathf.Min(count + 1, frameTimesMs.Length);
            double now = Time.unscaledTimeAsDouble;
            if (recentFrames.Count == 0)
                sampleStart = now;
            recentFrames.Enqueue(now);
            while (recentFrames.Peek() <= now - 1.0)
                recentFrames.Dequeue();

            if (!visible)
                return;
            float min = float.PositiveInfinity, max = 0, sum = 0;
            for (int i = 0; i < count; i++)
            {
                float frame = frameTimesMs[i];
                min = Mathf.Min(min, frame);
                max = Mathf.Max(max, frame);
                sum += frame;
            }
            string fpsLabel = now - sampleStart >= 1.0 ? $"{recentFrames.Count} FPS" : "Measuring FPS…";
            text = $"{fpsLabel}\n{ms:F2} last / {sum / count:F2} avg / {min:F2} min / {max:F2} max ms ({count} frames)";
        }

        private void OnGUI()
        {
            if (visible && Event.current.type == EventType.Repaint)
                GUI.Box(new Rect(8, 8, 358, 48), text);
        }
    }
}
