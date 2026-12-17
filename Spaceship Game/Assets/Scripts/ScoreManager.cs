using UnityEngine;

// 점수를 보관하는 곳. static이라서 씬에 놓지 않아도 어디서든 쓸 수 있어요.
public static class ScoreManager
{
    public static int Coins { get; private set; }          // 모은 코인 점수
    public static int AsteroidHits { get; private set; }   // 운석에 부딪힌 횟수

    // Play를 누를 때마다 점수를 0으로 되돌려요.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetScore()
    {
        Coins = 0;
        AsteroidHits = 0;
    }

    // Back to 0 when a new game starts (see GameSession).
    public static void ResetAll() => ResetScore();

    public static void AddCoin(int points)
    {
        Coins += points;
        Debug.Log($"Coin! Total = {Coins}");   // Console 창에 출력
    }

    public static void AddAsteroidHit()
    {
        AsteroidHits++;
        Debug.Log($"Asteroid hit! Total = {AsteroidHits}");
    }
}