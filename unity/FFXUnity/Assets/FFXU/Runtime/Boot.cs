using UnityEngine;

namespace FFXU.Runtime
{
    public sealed class Boot : MonoBehaviour
    {
        [SerializeField] private Material litMaterial = null;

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
