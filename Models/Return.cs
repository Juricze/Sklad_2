using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Sklad_2.Models
{
    public partial class Return : ObservableObject
    {
        [Key]
        [ObservableProperty]
        private int returnId;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FormattedReturnNumber))]
        private int returnYear;  // Year of return (e.g., 2025)

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FormattedReturnNumber))]
        private int returnSequence;  // Sequential number within the year (1, 2, 3...)

        public string FormattedReturnNumber => $"D{ReturnSequence:D4}/{ReturnYear}";  // Format: D0001/2025

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ReturnDateFormatted))]
        private DateTime returnDate;

        /// <summary>
        /// Interní PK původní účtenky (<see cref="Receipt.ReceiptId"/>) — pro FK / DB dotazy.
        /// Pro zobrazení uživateli použij <see cref="OriginalReceiptDisplay"/>.
        /// </summary>
        [ObservableProperty]
        private int originalReceiptId;

        /// <summary>
        /// Uživatelské číslo původní účtenky (např. U0351/2026). Není v DB — doplní se při načtení/vytvoření.
        /// </summary>
        [NotMapped]
        public string OriginalReceiptNumberFormatted { get; set; }

        /// <summary>Zobrazení původní účtenky: formátované číslo, jinak fallback #Id.</summary>
        [NotMapped]
        public string OriginalReceiptDisplay =>
            !string.IsNullOrWhiteSpace(OriginalReceiptNumberFormatted)
                ? OriginalReceiptNumberFormatted
                : $"#{OriginalReceiptId}";

        // Reference to loyalty customer (for TotalPurchases tracking on return)
        [ObservableProperty]
        private int? loyaltyCustomerId;

        // Seller info at the time of return
        [ObservableProperty]
        private string shopName;

        [ObservableProperty]
        private string shopAddress;

        [ObservableProperty]
        private string companyId;

        [ObservableProperty]
        private string vatId;

        [ObservableProperty]
        private bool isVatPayer;

        // Loyalty discount (proportional part of original receipt's loyalty discount for returned items)
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LoyaltyDiscountAmountFormatted))]
        [NotifyPropertyChangedFor(nameof(AmountToRefund))]
        [NotifyPropertyChangedFor(nameof(AmountToRefundFormatted))]
        private decimal loyaltyDiscountAmount;

        public string LoyaltyDiscountAmountFormatted => LoyaltyDiscountAmount > 0 ? $"-{LoyaltyDiscountAmount:C}" : string.Empty;

        // Refund totals
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(TotalRefundAmountFormatted))]
        [NotifyPropertyChangedFor(nameof(AmountToRefund))]
        [NotifyPropertyChangedFor(nameof(AmountToRefundFormatted))]
        private decimal totalRefundAmount;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(TotalRefundAmountWithoutVatFormatted))]
        private decimal totalRefundAmountWithoutVat;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(TotalRefundVatAmountFormatted))]
        private decimal totalRefundVatAmount;

        // Formatted properties
        public string TotalRefundAmountFormatted => $"{TotalRefundAmount:C}";
        public string TotalRefundAmountWithoutVatFormatted => $"{TotalRefundAmountWithoutVat:C}";
        public string TotalRefundVatAmountFormatted => $"{TotalRefundVatAmount:C}";
        public string ReturnDateFormatted => $"{ReturnDate:g}";

        /// <summary>
        /// Skutečná částka k vrácení zákazníkovi (PŘESNÁ hodnota s haléři, po odečtení poměrné části věrnostní slevy).
        /// DRY: Jediný zdroj pravdy pro částku vratky.
        /// </summary>
        public decimal AmountToRefund => TotalRefundAmount - LoyaltyDiscountAmount;

        /// <summary>
        /// Matematické zaokrouhlení částky vratky na celé koruny
        /// </summary>
        public decimal FinalRefundRounded => Math.Round(AmountToRefund, 0, MidpointRounding.AwayFromZero);

        /// <summary>
        /// Rozdíl zaokrouhlení vratky
        /// </summary>
        public decimal RefundRoundingAmount => FinalRefundRounded - AmountToRefund;

        /// <summary>
        /// True pokud existuje rozdíl zaokrouhlení vratky (není 0)
        /// </summary>
        public bool HasRefundRounding => RefundRoundingAmount != 0;

        public string AmountToRefundFormatted => $"{AmountToRefund:C}";

        /// <summary>
        /// Formátovaná finální částka vratky (zaokrouhlená na celé koruny)
        /// </summary>
        public string FinalRefundRoundedFormatted => $"{FinalRefundRounded:N0} Kč";

        /// <summary>
        /// Formátovaný rozdíl zaokrouhlení vratky
        /// </summary>
        public string RefundRoundingAmountFormatted => RefundRoundingAmount >= 0
            ? $"+{RefundRoundingAmount:F2} Kč"
            : $"{RefundRoundingAmount:F2} Kč";

        [ObservableProperty]
        private ObservableCollection<ReturnItem> items;

        // --- EET 2.0 (schema V26) ---

        [ObservableProperty]
        private int eetStatus;

        [ObservableProperty]
        private string eetPok;

        [ObservableProperty]
        private string eetMessageUuid;

        [ObservableProperty]
        private DateTime? eetFirstAttemptAt;

        [ObservableProperty]
        private DateTime? eetLastAttemptAt;

        [ObservableProperty]
        private int eetAttemptCount;

        [ObservableProperty]
        private string eetErrorMessage;

        public bool HasEetPok => !string.IsNullOrWhiteSpace(EetPok);

        public bool HasEetInfo => HasEetPok || EetStatus > 0 || EetAttemptCount > 0;

        public string EetStatusText => EetStatus switch
        {
            1 => "Čeká na odeslání",
            2 => "Evidováno",
            3 => "Odmítnuto",
            4 => "Nejasný výsledek",
            5 => "Po termínu (48 h)",
            _ => EetAttemptCount > 0 ? "Neodesláno" : "EET vypnuto / neodesláno"
        };

        public string EetPokFormatted => HasEetPok ? EetPok! : "—";
    }
}
