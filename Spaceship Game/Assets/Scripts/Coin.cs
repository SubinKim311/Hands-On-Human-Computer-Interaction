using UnityEngine;

public class Coin : MonoBehaviour
{
    [SerializeField] int points = 1;   // Inspector에서 바꿀 수 있는 코인 점수
    bool collected;                    // 이미 먹었는지 기억

    // Unity가 자동으로 호출: 다른 Collider가 내 Trigger 안으로 들어왔을 때
    void OnTriggerEnter(Collider other)
    {
        if (collected) return;                                    // 중복 방지
        if (!other.transform.root.CompareTag("Player")) return;  // 우주선만 반응

        collected = true;
        ScoreManager.AddCoin(points);
        Destroy(gameObject);   // 코인 사라짐
    }
}