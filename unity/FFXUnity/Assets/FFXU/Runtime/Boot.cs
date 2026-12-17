using UnityEngine;

namespace FFXU.Runtime
{
    public sealed class Boot : MonoBehaviour
    {
        [SerializeField] private Material litMaterial = null;

        // A player ignores the Editor's -quit and would run on. For the headless boot check
        // (-batchmode -quit) it quits after a couple of frames, unless the native game started
        // or a self-check runs: those (self-tests, benchmarks, shots) end with their own exit code.
        //
        // The one list of self-ending run prefixes. FpsHud, GameHost and SetupDiscovery read it through
        // IsSelfEndingArg; GameHost alone excludes --selftest-firstrun, because that check deliberately drives setup.
        internal static readonly string[] SelfEndingFlags = { "--selftest", "--bench", "--shot", "--ux-shots", "--world-frame-times", "--lua-eval" };

        /// <summary>Whether one command-line argument starts a self-ending run (prefix match, so values may follow '=').</summary>
        internal static bool IsSelfEndingArg(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return false;
            foreach (string flag in SelfEndingFlags)
                if (arg.StartsWith(flag, System.StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Whether the command line runs a self-check that ends the run itself (a self-test, benchmark or shot).</summary>
        internal static bool IsSelfEnding(string[] args)
        {
            foreach (string arg in args)
                if (IsSelfEndingArg(arg)) return true;
            return false;
        }

        internal static bool QuitAfterBoot()
        {
            if (!Application.isBatchMode) return false;
            string[] args = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(args, "-quit") < 0) return false;
            return !IsSelfEnding(args);
        }

#if !UNITY_EDITOR
        private int framesBeforeQuit = 2;
        private void Update()
        {
            if (!QuitAfterBoot())
            {
                if (!GameSettings.Flag("boot-first-frame")) enabled = false;
                return;
            }
            if (GameHost.Instance is { Started: true } || --framesBeforeQuit > 0)
                return;
            // a game that failed to start (a bad --game-dir) exits 1, not a silent 0
            bool failed = GameHost.Instance is { Error: { Length: > 0 } };
            Debug.Log($"FFXU boot quit (-batchmode -quit, exit {(failed ? 1 : 0)})");
            SelfTestExit.Quit(failed ? 1 : 0);
            enabled = false;
        }
#endif

        private bool _loggedFirstFrame;
        private void LateUpdate()
        {
            if (_loggedFirstFrame || !GameSettings.Flag("boot-first-frame") || !GameSettings.Flag("no-game")) return;
            _loggedFirstFrame = true;
            Debug.Log($"FFXU boot: no-game first frame at {Time.realtimeSinceStartupAsDouble:F3}s");
        }

        private void Awake()
        {
            if (QuitAfterBoot() && (Paths.ExplicitGame == null || GameSettings.Flag("no-game")))
            {
                if (Camera.main is Camera camera)
                    camera.transform.LookAt(new Vector3(0, 0.65f, 0));
                Spawn(PrimitiveType.Plane, Vector3.zero);
                Spawn(PrimitiveType.Cube, new Vector3(-0.9f, 0.5f, 0)).Rotate(0, 25, 0);
                Spawn(PrimitiveType.Sphere, new Vector3(0.9f, 0.5f, 0.3f));
                gameObject.AddComponent<FpsOverlay>();
            }
            else if (Camera.main is Camera camera)
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
            }
            Debug.Log(BuildFlavor.IsRelease ? "FFXU boot ok (release)" : "FFXU boot ok (dev)");
        }

        private Transform Spawn(PrimitiveType kind, Vector3 position)
        {
            GameObject primitive = GameObject.CreatePrimitive(kind);
            primitive.transform.SetParent(transform);
            primitive.transform.localPosition = position;
            if (litMaterial != null)
                primitive.GetComponent<Renderer>().sharedMaterial = litMaterial;
            return primitive.transform;
        }
    }
}
