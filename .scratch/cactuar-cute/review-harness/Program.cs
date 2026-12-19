using System;
using System.Diagnostics;
using System.IO;
using FFXU.Runtime.UI;
namespace Harness
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            // args: outDir lookCount tag
            string outDir = args[0]; int looks = int.Parse(args[1]); string tag = args[2];
            for (int look = 0; look < looks; look++)
            {
                Stats.Reset();
                var sw = Stopwatch.StartNew();
                var pixels = AutosaveCactuarSprite.BuildPixels((AutosaveCactuarSprite.Look)look);
                sw.Stop();
                var bytes = new byte[pixels.Length * 4];
                for (int i = 0; i < pixels.Length; i++) { bytes[i * 4] = pixels[i].r; bytes[i * 4 + 1] = pixels[i].g; bytes[i * 4 + 2] = pixels[i].b; bytes[i * 4 + 3] = pixels[i].a; }
                File.WriteAllBytes(Path.Combine(outDir, tag + "-look" + look + ".rgba"), bytes);
                // timing: the median of 7 more builds (the first includes JIT)
                var times = new double[7];
                for (int i = 0; i < times.Length; i++) { var s2 = Stopwatch.StartNew(); AutosaveCactuarSprite.BuildPixels((AutosaveCactuarSprite.Look)look); s2.Stop(); times[i] = s2.Elapsed.TotalMilliseconds; }
                Array.Sort(times);
                Console.WriteLine(tag + " " + Stats.Line(((AutosaveCactuarSprite.Look)look).ToString(), AutosaveCactuarSprite.FrameCount) +
                    " buildMedianMs=" + times[times.Length / 2].ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                    " firstMs=" + sw.Elapsed.TotalMilliseconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
            }
            return 0;
        }
    }
}
