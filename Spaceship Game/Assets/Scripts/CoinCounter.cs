using TMPro;
using UnityEngine;

/// <summary>
/// Shows the number of collected coins inside the big round gauge of the cockpit (left pillar):
/// a dark disk covers the gauge's center, with the coin icon above the number.
/// The number briefly grows and flashes each time a coin is collected.
/// </summary>
public class CoinCounter : MonoBehaviour
{
    [Tooltip("The round gauge screen the counter is drawn on.")]
    [SerializeField] Transform m_Gauge;
    [Tooltip("The pilot seat: the counter faces the pilot's head above it.")]
    [SerializeField] Transform m_Seat;
    [SerializeField] Texture2D m_CoinIcon;
    [SerializeField] Color m_NumberColor = new Color(1f, 0.62f, 0.18f);
    [SerializeField] Color m_FlashColor = new Color(1f, 0.95f, 0.6f);
    [Tooltip("Size of the number when a coin is collected, compared to its normal size.")]
    [SerializeField] float m_PopScale = 1.4f;
    [Tooltip("Duration of the grow and flash effect, in seconds.")]
    [SerializeField] float m_PopTime = 0.35f;

    TextMeshProUGUI m_Number;
    int m_DisplayedCoins = -1;
    float m_PopTimer;

    void Start()
    {
        var canvas = CockpitDisplay.CreateCanvas("Coin Counter", m_Gauge, m_Seat, 60f, 0.002f);

        // Dark disk hiding the gauge's original label, coin icon, number.
        CockpitDisplay.AddImage(canvas, CockpitDisplay.Disk, new Vector2(42f, 42f), Vector2.zero).color = CockpitDisplay.Background;
        CockpitDisplay.AddImage(canvas, m_CoinIcon, new Vector2(18f, 18f), new Vector2(0f, 10f));
        m_Number = CockpitDisplay.AddText(canvas, 17f, new Vector2(42f, 20f), new Vector2(0f, -8f));
        m_Number.color = m_NumberColor;
    }

    void Update()
    {
        if (m_Number == null)
            return;

        if (ScoreManager.Coins != m_DisplayedCoins)
        {
            if (m_DisplayedCoins >= 0)
                m_PopTimer = m_PopTime; // Not on the first display
            m_DisplayedCoins = ScoreManager.Coins;
            m_Number.text = m_DisplayedCoins.ToString();
        }

        // Grow and flash, then smoothly back to normal.
        var pop = 0f;
        if (m_PopTimer > 0f)
        {
            m_PopTimer -= Time.deltaTime;
            pop = Mathf.Clamp01(m_PopTimer / m_PopTime);
        }
        m_Number.rectTransform.localScale = Vector3.one * Mathf.Lerp(1f, m_PopScale, pop);
        m_Number.color = Color.Lerp(m_NumberColor, m_FlashColor, pop);
    }
}
