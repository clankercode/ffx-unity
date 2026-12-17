// FFXU (lane B536, exchange-stolen-autosale): which spoils cards show in the gear exchange.
#nullable enable
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B536: the one rule for the cards on the battle results' spoils page. The gear exchange
    /// (<c>TkBtlEndCtrl</c> 0x1c-0x29) replaces the gil and item pages with Equipment held beside Equipment won;
    /// every other card of the spoils row goes out with them and comes back when the page leaves the exchange.
    /// A card is part of the exchange when it carries <see cref="InExchangeClass"/> (Equipment held, Equipment
    /// won); a card of the spoils row without it never shows in the exchange. Stated once here so the next card
    /// follows the rule instead of being listed by name.
    /// </summary>
    internal static class ExchangeCards
    {
        /// <summary>The class a spoils card carries when it is part of the gear exchange.</summary>
        internal const string InExchangeClass = "br-in-exchange";

        /// <summary>Whether <paramref name="card"/> is one of the exchange's own cards.</summary>
        internal static bool ShownInExchange(VisualElement card) => card.ClassListContains(InExchangeClass);

        /// <summary>Whether a spoils card with content shows on the page as laid out now.</summary>
        internal static bool Shows(bool exchange, VisualElement card) => !exchange || ShownInExchange(card);
    }
}
