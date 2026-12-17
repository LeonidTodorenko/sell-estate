using RealEstateInvestment.Enums;

namespace RealEstateInvestment.Helpers;

public static class WalletTransactionDirection
{
    // Amounts in the transaction journal are recorded as positive magnitudes.
    public static int? Sign(TransactionType type) => type switch
    {
        TransactionType.Deposit or TransactionType.ShareMarketSell or TransactionType.Buyback or
        TransactionType.RentIncome or TransactionType.InvestmentRefund or TransactionType.WithdrawalRefund or
        TransactionType.ReferralReward or TransactionType.ClubFeeIncome => 1,
        TransactionType.Investment or TransactionType.Withdrawal or TransactionType.ShareMarketBuy or
        TransactionType.ReferralCodePurchase or TransactionType.CancelListingFee or TransactionType.ShareMarketFee => -1,
        _ => null
    };

    public static decimal? Delta(TransactionType type, decimal amount) =>
        amount >= 0 && Sign(type) is { } sign ? amount * sign : null;
}
