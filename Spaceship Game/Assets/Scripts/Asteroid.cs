using UnityEngine;

public class Asteroid : MonoBehaviour
{
    bool alreadyHit;   // 이미 부딪혔는지 기억

    void OnTriggerEnter(Collider other)
    {
        if (alreadyHit) return;
        if (!other.transform.root.CompareTag("Player")) return;

        alreadyHit = true;
        ScoreManager.AddAsteroidHit();
    }
}