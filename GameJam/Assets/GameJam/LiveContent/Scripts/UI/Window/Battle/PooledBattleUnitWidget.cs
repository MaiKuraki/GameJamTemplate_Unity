using UnityEngine;
using UnityEngine.UI;
using TMPro;
using CycloneGames.Factory.Runtime;

namespace GameJam.UI
{
    /// <summary>
    /// A pooled widget that displays information about a battle unit:
    /// - HP Bar
    /// - Name
    /// - Avatar/Icon
    /// </summary>
    [AddComponentMenu("GameJam/UI/Battle/Pooled Battle Unit Widget")]
    public class PooledBattleUnitWidget : MonoBehaviour, IPoolable
    {
        [Header("Components")]
        [SerializeField] private AdvancedProgressBar _hpBar;
        [SerializeField] private TMP_Text _nameText;
        [SerializeField] private Image _avatarImage;
        
        // Expose HP Bar for configuration if needed
        public AdvancedProgressBar HPBar => _hpBar;

        public void Setup(string unitName, Sprite avatarIcon, float initialHP = -1f, float maxHP = -1f)
        {
            if (_nameText != null)
            {
                _nameText.text = unitName ?? "";
                _nameText.gameObject.SetActive(!string.IsNullOrEmpty(unitName));
            }

            if (_avatarImage != null)
            {
                _avatarImage.sprite = avatarIcon;
                _avatarImage.gameObject.SetActive(avatarIcon != null);
            }

            if (_hpBar != null)
            {
                if (maxHP > 0) _hpBar.MaxValue = maxHP;
                if (initialHP >= 0) _hpBar.SetValueImmediate(initialHP);
            }
        }

        public void SetHP(float currentHP, bool animate = true)
        {
            if (_hpBar != null)
            {
                _hpBar.SetValue(currentHP, animate);
            }
        }

        #region IPoolable Implementation
        public void OnSpawned()
        {
            gameObject.SetActive(true);
            
            // Nested poolable initialization if needed?
            // The HPBar inside is a component on child, not spawned separately here.
            // But if PooledAdvancedProgressBar needs spawn logic, we might need to call it?
            // "PooledAdvancedProgressBar.OnSpawned" effectively just sets Active=true.
            // Since we set Active=true here, the child components awake/enable naturally.
            // So we don't need to manually call OnSpawned on the child bar unless it does specific logic.
            // PooledAdvancedProgressBar.OnSpawned only does gameObject.SetActive(true).
        }

        public void OnDespawned()
        {
            gameObject.SetActive(false);
        }

        public void Dispose()
        {
            if (this != null && gameObject != null)
            {
                Destroy(gameObject);
            }
        }
        #endregion
    }
}
