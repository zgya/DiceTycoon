using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Config;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>一张卡的正反面：卡框（按牌堆）、插图、名字、效果说明、文案；背面是牌堆卡背</summary>
    public sealed class CardFaceView : MonoBehaviour
    {
        public GameObject front;
        public ArtImage frame;
        public ArtImage art;
        public Text nameText;
        public Text effectText;
        /// <summary>风味文案（小卡上可以为空）</summary>
        public Text flavorText;
        public ArtImage back;
        public Text backText;

        public CardDef Card { get; private set; }

        public void ShowFront(CardDef card)
        {
            Card = card;
            front.SetActive(true);
            back.gameObject.SetActive(false);
            if (card == null) return;
            frame.SetArt(ArtNames.CardFrame(card.Deck), DeckColor(card.Deck));
            art.SetArt(card.Art);
            nameText.text = card.Name;
            effectText.text = card.EffectText;
            if (flavorText != null) flavorText.text = card.Text;
        }

        public void ShowBack(DeckType deck)
        {
            front.SetActive(false);
            back.gameObject.SetActive(true);
            back.SetArt(ArtNames.CardBack(deck), DeckColor(deck));
            if (backText != null) backText.text = GameText.DeckName(deck);
        }

        public static Color DeckColor(DeckType deck)
            => deck == DeckType.Chance ? new Color32(0xF5, 0xC3, 0x42, 0xFF) : new Color32(0x8E, 0x6C, 0xD9, 0xFF);
    }
}
