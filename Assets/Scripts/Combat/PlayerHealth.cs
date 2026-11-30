using UnityEngine;

public class PlayerHealth : MonoBehaviour
{
    [Header("Health")]
    public int maxHealth = 20;

    private int currentHealth;

    public int CurrentHealth => currentHealth;

    [SerializeField] private DeathScreen deathScreen;

    public void RestoreSavedHealth(int maximum, int health, int shield)
    {
        if (maximum <= 0 || health < 0 || health > maximum || shield < 0)
            throw new System.ArgumentException("Invalid saved player health.");
        maxHealth = maximum;
        currentHealth = health;
        CurrentShield = shield;
    }
    public bool IsDead => currentHealth <= 0;
    public event System.Action<int> DamageTaken;

    [Header("Shield")]
    public int CurrentShield { get; private set; }


    private void Awake()
    {
        currentHealth = maxHealth;
        CurrentShield = 0;
    }


    public void TakeDamage(int damage)
    {
        if (IsDead || damage <= 0)
            return;

        int previousHealth = currentHealth;

        int damageToShield = Mathf.Min(CurrentShield, damage);

        CurrentShield -= damageToShield;
        damage -= damageToShield;

        if (damage > 0) currentHealth -= damage;

        currentHealth = Mathf.Max(currentHealth, 0);
        if (currentHealth < previousHealth) DamageTaken?.Invoke(previousHealth - currentHealth);

        Debug.Log($"[Player] Took damage. Health: {currentHealth}/{maxHealth} | Shield: {CurrentShield}");
        NotifyMultiplayerVitalsChanged();
        if (IsDead) Die();
    }


    public void Heal(int amount)
    {
        if (IsDead || amount <= 0) return;

        currentHealth += amount;
        currentHealth = Mathf.Min(currentHealth, maxHealth);

        Debug.Log($"[Player] Healed {amount}. Health: {currentHealth}/{maxHealth}");
        NotifyMultiplayerVitalsChanged();
    }


    public void AddShield(int amount)
    {
        if (IsDead || amount <= 0)
            return;

        CurrentShield += amount;

        Debug.Log($"[Player] Gained {amount} shield. Health: {currentHealth}/{maxHealth} | Shield: {CurrentShield}");
        NotifyMultiplayerVitalsChanged();
    }

    public void ClearShield()
    {
        CurrentShield = 0;

        Debug.Log("[Player] Shield cleared.");
        NotifyMultiplayerVitalsChanged();
    }

    private void Die()
    {
        Debug.Log("Player died. Starting death screen.", this);
        deathScreen.ShowDeathScreen();
    }

    public void IncreaseMaxHealthAndFullyHeal(int amount)
    {
        if (IsDead || amount <= 0)
            return;

        maxHealth += amount;
        currentHealth = maxHealth;

        Debug.Log($"[Player] Max health increased by {amount}. Fully healed: {currentHealth}/{maxHealth}");
        NotifyMultiplayerVitalsChanged();
    }

    public void SetHealthFromNetwork(int health, int shield)
    {
        int previousHealth = currentHealth;
        currentHealth = Mathf.Clamp(health, 0, maxHealth);
        CurrentShield = Mathf.Max(0, shield);
        if (currentHealth < previousHealth) DamageTaken?.Invoke(previousHealth - currentHealth);

        Debug.Log($"[Player] Network health updated. Health: {currentHealth}/{maxHealth} | Shield: {CurrentShield}"
        );
    }

    private void NotifyMultiplayerVitalsChanged()
    {
        NetworkCombatManager.Instance?.ReportLocalPlayerVitals(this);
    }
}
