using UnityEngine;
// The glowing light on the ship.
// Flashes red while its task is unsolved and turns green when the task is done.// The glowing light on the ship.
// Flashes red while its task is unsolved and turns green when the task is done.
public class RepairPoint : MonoBehaviour
{
    public RepairTask task;
    public Renderer lightRenderer;
    public Color brokenColor = Color.red;
    public Color fixedColor = Color.green;

    bool repaired;
    Material mat;

    void Start()
    {
        mat = lightRenderer.material;
        mat.EnableKeyword("_EMISSION");
        task.onCompleted += () => repaired = true;
    }

    void Update()
    {
        Color c = repaired ? fixedColor : brokenColor * Mathf.PingPong(Time.time * 2f, 1f) * 3f;
        mat.SetColor("_EmissionColor", c);
    }
}