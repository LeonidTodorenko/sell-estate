using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;
using RealEstateInvestment.Enums;
using RealEstateInvestment.Helpers;
using RealEstateInvestment.Models;
using System.Text.Json;

namespace RealEstateInvestment.Services.Demo;

public interface IDemoTemplateSeeder
{
    Task<DemoUser?> EnsureTemplateExistsAsync(CancellationToken cancellationToken = default);
}

public sealed class DemoTemplateSeeder : IDemoTemplateSeeder
{
    private readonly AppDbContext _db;
    private readonly ILogger<DemoTemplateSeeder> _logger;

    public DemoTemplateSeeder(AppDbContext db, ILogger<DemoTemplateSeeder> logger) =>
        (_db, _logger) = (db, logger);

    public async Task<DemoUser?> EnsureTemplateExistsAsync(CancellationToken cancellationToken = default)
    {
        var existing = await _db.DemoUsers.SingleOrDefaultAsync(x => x.IsTemplate, cancellationToken);
        if (existing is not null) return existing;

        var properties = await _db.Properties.AsNoTracking()
            .Where(x => x.TotalShares >= 2 && x.Price >= x.TotalShares * 0.01m && x.Status != "declined")
            .OrderByDescending(x => x.MonthlyRentalIncome > 0)
            .ThenByDescending(x => x.Status == "available")
            .ThenBy(x => x.CreatedAt)
            .Take(DemoTemplateDefaults.PropertyCount)
            .ToListAsync(cancellationToken);
        if (properties.Count == 0)
        {
            _logger.LogWarning("Demo template was not created because no Properties exist.");
            return null;
        }

        await using var dbTransaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var template = new DemoUser
        {
            DemoCode = DemoTemplateDefaults.TemplateCode,
            FullName = DemoTemplateDefaults.TemplateFullName,
            Email = DemoTemplateDefaults.TemplateEmail,
            PasswordHash = PasswordHasher.HashPassword(DemoTemplateDefaults.TemplatePassword),
            SecretWord = DemoTemplateDefaults.TemplateSecretWord,
            Role = "investor",
            UserRole = UserRole.Investor,
            KycStatus = "verified",
            WalletBalance = DemoTemplateDefaults.StartingWalletBalance,
            IsEmailConfirmed = true,
            ClientNumber = DemoTemplateDefaults.TemplateClientNumber,
            TermsAcceptedAt = now.AddDays(-30),
            TermsVersion = DemoTemplateDefaults.TermsVersion,
            IsTemplate = true,
            IsActive = false,
            CreatedAt = now.AddMonths(-4)
        };
        _db.DemoUsers.Add(template);

        var investments = properties.Select((property, index) => new DemoInvestment
        {
            DemoUserId = template.Id, PropertyId = property.Id,
            Shares = Math.Min(DemoTemplateDefaults.InvestmentShares[index], property.TotalShares - (index == properties.Count - 1 ? 1 : 0)),
            InvestedAmount = Math.Round(SharePrice(property) * Math.Min(DemoTemplateDefaults.InvestmentShares[index], property.TotalShares - (index == properties.Count - 1 ? 1 : 0)), 2),
            CreatedAt = template.CreatedAt.AddDays(index + 1)
        }).ToList();
        var investedCost = investments.Sum(x => x.InvestedAmount);
        var pendingProperty = properties[^1];
        var pendingShares = Math.Min(pendingProperty.TotalShares - investments[^1].Shares, Math.Max(1, DemoTemplateDefaults.InvestmentShares[properties.Count - 1] / 2));
        var reserveAmount = Math.Round(SharePrice(pendingProperty) * pendingShares, 2);
        var primary = properties[0];
        var rentPerMonth = primary.MonthlyRentalIncome > 0
            ? primary.MonthlyRentalIncome / primary.TotalShares * investments[0].Shares : 0m;
        var deposit = DemoTemplateDefaults.StartingWalletBalance + investedCost + reserveAmount;
        _db.DemoUserTransactions.Add(new DemoUserTransaction
        {
            DemoUserId = template.Id, Type = TransactionType.Deposit, Amount = deposit,
            Timestamp = template.CreatedAt, Notes = "Initial demo funds"
        });
        _db.DemoInvestments.AddRange(investments);
        _db.DemoUserTransactions.AddRange(investments.Select((investment, index) => new DemoUserTransaction
        {
            DemoUserId = template.Id, Type = TransactionType.Investment,
            Amount = investment.InvestedAmount, Shares = investment.Shares,
            PropertyId = investment.PropertyId, PropertyTitle = properties[index].Title,
            Timestamp = investment.CreatedAt, Notes = "Demo investment confirmed"
        }));

        decimal receivedRent = 0m;
        var rents = new List<(DateTime Date, decimal Amount)>();
        for (var month = 3; month >= 1; month--)
        {
            var amount = Math.Round(rentPerMonth * DemoTemplateDefaults.RentalMultipliers[3 - month], 2);
            var date = now.AddMonths(-month);
            if (amount <= 0) continue;
            rents.Add((date, amount));
            receivedRent += amount;
            _db.DemoRentalIncomes.Add(new DemoRentalIncome
            {
                DemoInvestorId = template.Id, PropertyId = primary.Id, Amount = amount, PayoutDate = date,
                PayoutMonth = new DateTime(date.Year, date.Month, 1, 0, 0, 0, DateTimeKind.Utc)
            });
            _db.DemoUserTransactions.Add(new DemoUserTransaction
            {
                DemoUserId = template.Id, Type = TransactionType.RentIncome, Amount = amount,
                PropertyId = primary.Id, PropertyTitle = primary.Title, Timestamp = date, Notes = "Demo rental income"
            });
        }

        var application = new DemoInvestmentApplication
        {
            DemoUserId = template.Id, PropertyId = pendingProperty.Id, RequestedShares = pendingShares,
            RequestedAmount = reserveAmount, Status = "pending", StepNumber = 1, CreatedAt = now.AddDays(-3)
        };
        var debit = new DemoUserTransaction
        {
            DemoUserId = template.Id, Type = TransactionType.Investment, Amount = reserveAmount,
            Shares = pendingShares, PropertyId = pendingProperty.Id, PropertyTitle = pendingProperty.Title,
            Timestamp = application.CreatedAt, Notes = "Demo investment reservation"
        };
        _db.DemoInvestmentApplications.Add(application);
        _db.DemoUserTransactions.Add(debit);
        _db.DemoActionLogs.Add(new DemoActionLog
        {
            DemoUserId = template.Id, Action = "ApplicateForInvestment", Timestamp = application.CreatedAt,
            Details = JsonSerializer.Serialize(new { sourceId = application.Id, transactionId = debit.Id,
                affectedUser = template.Id, propertyId = pendingProperty.Id, shares = pendingShares, amount = reserveAmount })
        });
        template.WalletBalance = deposit - investedCost - reserveAmount + receivedRent;

        var offerInvestment = investments[0];
        var price = SharePrice(primary);
        var offerShares = Math.Min(DemoTemplateDefaults.OfferShares, offerInvestment.Shares);
        var locked = Math.Round(offerInvestment.InvestedAmount * offerShares / offerInvestment.Shares, 2);
        offerInvestment.Shares -= offerShares;
        offerInvestment.InvestedAmount -= locked;
        _db.DemoShareOffers.Add(new DemoShareOffer
        {
            DemoSellerId = template.Id, PropertyId = primary.Id, DemoInvestmentId = offerInvestment.Id,
            SharesForSale = offerShares, LockedInvestedAmount = locked,
            StartPricePerShare = Math.Round(price * DemoTemplateDefaults.OfferMarkup, 2),
            BuyoutPricePerShare = Math.Round(price * DemoTemplateDefaults.BuyoutMarkup, 2),
            ExpirationDate = now.AddDays(21), CreatedAt = now.AddDays(-2), IsActive = true
        });

        // New snapshots use the cash and positions at the snapshot date. Existing reports are untouched.
        for (var month = 3; month >= 0; month--)
        {
            var date = now.AddMonths(-month);
            var rent = rents.Where(x => x.Date <= date).Sum(x => x.Amount);
            var wallet = deposit - investedCost + rent - (application.CreatedAt <= date ? reserveAmount : 0m);
            _db.DemoMonthlyReports.Add(new DemoMonthlyReport
            {
                DemoUserId = template.Id, ReportMonth = new DateTime(date.Year, date.Month, 1, 0, 0, 0, DateTimeKind.Utc),
                WalletBalance = wallet, InvestmentValue = investedCost, RentalIncome = rent,
                TotalCapital = wallet + investedCost + (application.CreatedAt <= date ? reserveAmount : 0m),
                CapitalChange = month == 3 ? 0m : rents.Where(x => x.Date == date).Sum(x => x.Amount), GeneratedAt = date
            });
        }
        _db.DemoKycDocuments.AddRange(Kyc(template.Id, "passport", now.AddMonths(-4)), Kyc(template.Id, "iban", now.AddMonths(-4).AddDays(1)));
        _db.DemoMessages.AddRange(
            Message(template.Id, "Welcome to Demo", "Your sandbox portfolio is ready.", now.AddMonths(-4)),
            Message(template.Id, "Investment confirmed", "Your demo investments were added.", now.AddMonths(-3)),
            Message(template.Id, "Rental income received", "The latest demo rent was credited.", now.AddMonths(-1)),
            Message(template.Id, "Monthly portfolio report", "Your demo portfolio report is available.", now.AddDays(-2)));

        _db.DemoActionLogs.Add(new DemoActionLog
        {
            DemoUserId = template.Id, Action = "TemplateSeeded",
            Details = $"W4-Fix3; Created from {properties.Count} read-only properties.", Timestamp = now
        });

        await _db.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);
        return template;
    }

    private static decimal SharePrice(Property p) => p.TotalShares > 0 ? p.Price / p.TotalShares : p.Price;
    private static DemoKycDocument Kyc(Guid id, string type, DateTime at) =>
        new() { DemoUserId = id, Type = type, Base64File = string.Empty, Status = "approved", UploadedAt = at };
    private static DemoMessage Message(Guid id, string title, string content, DateTime at) =>
        new() { DemoRecipientId = id, Title = title, Content = content, CreatedAt = at };
}
