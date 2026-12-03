using UnityEngine;

namespace FFXU.Runtime
{
    public sealed class Boot : MonoBehaviour
    {
        [SerializeField] private Material litMaterial = null;

#if !UNITY_EDITOR
        // A player ignores the Editor's -quit and would run on. For the headless boot check
        // (-batchmode -quit) it quits after a couple of frames, unless the native game started:
        // a run with the game (self-tests, benchmarks) ends itself with its own exit code.
        private int framesBeforeQuit = 2;

        private void Update()
        {
            if (!Application.isBatchMode || System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-quit") < 0)
            {
                enabled = false;
                return;
            }
            if (GameHost.Instance is { Started: true } || --framesBeforeQuit > 0)
                return;
            // a game that failed to start (a bad --game-dir) exits 1, not a silent 0
            bool failed = GameHost.Instance is { Error: { Length: > 0 } };
            Debug.Log($"FFXU boot quit (-batchmode -quit, exit {(failed ? 1 : 0)})");
            Application.Quit(failed ? 1 : 0);
            enabled = false;
        }
#endif

        private void Awake()
        {
            if (Camera.main is Camera camera)
                camera.transform.LookAt(new Vector3(0, 0.65f, 0));

            Spawn(PrimitiveType.Plane, Vector3.zero);
            Spawn(PrimitiveType.Cube, new Vector3(-0.9f, 0.5f, 0)).Rotate(0, 25, 0);
            Spawn(PrimitiveType.Sphere, new Vector3(0.9f, 0.5f, 0.3f));
            gameObject.AddComponent<FpsOverlay>();
            Debug.Log("FFXU boot ok");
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
