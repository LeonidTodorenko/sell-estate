using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;
using RealEstateInvestment.Helpers;
using RealEstateInvestment.Models;
using RealEstateInvestment.Enums;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RealEstateInvestment.Services.Demo;

public sealed record CreateDemoAccountRequest(string FullName, string Email, string Password,
    string? DemoCode = null, DateTime? ExpiresAt = null);

public interface IDemoAccountFactory
{
    Task<DemoUser> CreateFromTemplateAsync(CreateDemoAccountRequest request,
        CancellationToken cancellationToken = default);
    Task<DemoUser> ResetFromTemplateAsync(Guid demoUserId,
        CancellationToken cancellationToken = default);
}

public sealed class DemoAccountFactory : IDemoAccountFactory
{
    private readonly AppDbContext _db;
    private readonly IDemoTemplateSeeder _seeder;

    public DemoAccountFactory(AppDbContext db, IDemoTemplateSeeder seeder) => (_db, _seeder) = (db, seeder);

    public async Task<DemoUser> CreateFromTemplateAsync(CreateDemoAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FullName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Email);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Password);
        var email = request.Email.Trim().ToLowerInvariant();
        var demoCode = string.IsNullOrWhiteSpace(request.DemoCode)
            ? $"DEMO-{Guid.NewGuid():N}"[..13].ToUpperInvariant()
            : request.DemoCode.Trim();
        if (await _db.DemoUsers.AnyAsync(x => x.Email == email, cancellationToken))
            throw new InvalidOperationException($"Demo user with email '{email}' already exists.");
        if (await _db.DemoUsers.AnyAsync(x => x.DemoCode == demoCode, cancellationToken))
            throw new InvalidOperationException($"Demo account with code '{demoCode}' already exists.");

        var template = await _seeder.EnsureTemplateExistsAsync(cancellationToken)
            ?? throw new InvalidOperationException("At least one Property is required to create the demo template.");
        await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
        var state = await LoadTemplateStateAsync(template.Id, cancellationToken);
        await ValidateTemplateAsync(template, state, cancellationToken);
        var now = DateTime.UtcNow;
        var account = new DemoUser
        {
            DemoCode = demoCode,
            FullName = request.FullName.Trim(), Email = email,
            PasswordHash = PasswordHasher.HashPassword(request.Password), SecretWord = template.SecretWord,
            Role = template.Role, UserRole = template.UserRole, Permissions = template.Permissions,
            KycStatus = template.KycStatus, WalletBalance = template.WalletBalance,
            Address = template.Address, AvatarBase64 = template.AvatarBase64,
            IsEmailConfirmed = true, ClientNumber = await UniqueClientNumber(cancellationToken),
            TermsAcceptedAt = now, TermsVersion = template.TermsVersion,
            IsTemplate = false, IsActive = true, CreatedAt = now, LastActiveAt = now,
            ExpiresAt = request.ExpiresAt
        };
        _db.DemoUsers.Add(account);
        AddTemplateState(account, template, state, now);
        _db.DemoActionLogs.Add(new DemoActionLog
        {
            DemoUserId = account.Id, Action = "DemoAccountCreated",
            Details = $"Cloned from template {template.DemoCode}.", Timestamp = now
        });

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return account;
    }

    public async Task<DemoUser> ResetFromTemplateAsync(Guid demoUserId,
        CancellationToken cancellationToken = default)
    {
        var template = await _seeder.EnsureTemplateExistsAsync(cancellationToken)
            ?? throw new InvalidOperationException("At least one Property is required to reset a demo account.");
        var account = await _db.DemoUsers.SingleOrDefaultAsync(x => x.Id == demoUserId, cancellationToken)
            ?? throw new KeyNotFoundException("Demo account was not found.");
        if (account.IsTemplate)
            throw new InvalidOperationException("The demo template cannot be reset.");

        await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
        var state = await LoadTemplateStateAsync(template.Id, cancellationToken);

        await ValidateTemplateAsync(template, state, cancellationToken);

        // Preserve counterpart records. Offers with another user's bid remain as inactive history.
        await _db.DemoShareOfferBids.Where(x => x.DemoBidderId == account.Id)
            .ExecuteDeleteAsync(cancellationToken);
        var retainedOffers = await _db.DemoShareOfferBids.Where(x => x.DemoOffer.DemoSellerId == account.Id)
            .Select(x => x.DemoOfferId).Distinct().ToListAsync(cancellationToken);
        await _db.DemoShareOffers.Where(x => x.DemoSellerId == account.Id && retainedOffers.Contains(x.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsActive, false)
                .SetProperty(x => x.SharesForSale, 0).SetProperty(x => x.LockedInvestedAmount, 0m)
                .SetProperty(x => x.DemoInvestmentId, (Guid?)null), cancellationToken);
        await _db.DemoShareOffers.Where(x => x.DemoSellerId == account.Id && !retainedOffers.Contains(x.Id))
            .ExecuteDeleteAsync(cancellationToken);
        await _db.DemoInvestments.Where(x => x.DemoUserId == account.Id).ExecuteDeleteAsync(cancellationToken);
        await _db.DemoInvestmentApplications.Where(x => x.DemoUserId == account.Id).ExecuteDeleteAsync(cancellationToken);
        await _db.DemoRentalIncomes.Where(x => x.DemoInvestorId == account.Id).ExecuteDeleteAsync(cancellationToken);
        await _db.DemoUserTransactions.Where(x => x.DemoUserId == account.Id).ExecuteDeleteAsync(cancellationToken);
        await _db.DemoKycDocuments.Where(x => x.DemoUserId == account.Id).ExecuteDeleteAsync(cancellationToken);
        await _db.DemoMessages.Where(x => x.DemoRecipientId == account.Id).ExecuteDeleteAsync(cancellationToken);
        await _db.DemoMonthlyReports.Where(x => x.DemoUserId == account.Id).ExecuteDeleteAsync(cancellationToken);
        await _db.DemoActionLogs.Where(x => x.DemoUserId == account.Id).ExecuteDeleteAsync(cancellationToken);

        var now = DateTime.UtcNow;
        account.Role = template.Role;
        account.UserRole = template.UserRole;
        account.Permissions = template.Permissions;
        account.KycStatus = template.KycStatus;
        account.IsBlocked = template.IsBlocked;
        account.WalletBalance = template.WalletBalance;
        account.PhoneNumber = template.PhoneNumber;
        account.Address = template.Address;
        account.AvatarBase64 = template.AvatarBase64;
        account.IsEmailConfirmed = template.IsEmailConfirmed;
        account.TermsAcceptedAt = now;
        account.TermsVersion = template.TermsVersion;
        account.KycContractSentAt = template.KycContractSentAt;
        account.KycContractVersion = template.KycContractVersion;
        account.LastActiveAt = now;
        account.IsDeleted = false;
        account.DeletedAt = null;

        AddTemplateState(account, template, state, now);
        _db.DemoActionLogs.Add(new DemoActionLog
        {
            DemoUserId = account.Id, Action = "DemoAccountReset",
            Details = $"Reset from template {template.DemoCode}.", Timestamp = now
        });

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return account;
    }

    private void AddTemplateState(DemoUser account, DemoUser template, TemplateState state, DateTime now)
    {
        var investments = state.Investments;
        var applications = state.Applications;
        var rentals = state.Rentals;
        var userTransactions = state.UserTransactions;
        var documents = state.Documents;
        var messages = state.Messages;
        var offers = state.Offers;
        var bids = state.Bids;

        _db.DemoMonthlyReports.AddRange(state.MonthlyReports.Select(x => new DemoMonthlyReport
        {
            DemoUserId = account.Id,
            ReportMonth = ShiftMonth(x.ReportMonth, state.SnapshotAt, now),
            WalletBalance = x.WalletBalance,
            InvestmentValue = x.InvestmentValue,
            RentalIncome = x.RentalIncome,
            TotalCapital = x.TotalCapital,
            CapitalChange = x.CapitalChange,
            GeneratedAt = Shift(x.GeneratedAt, state.SnapshotAt, now)
        }));

        var investmentMap = investments.ToDictionary(x => x.Id, _ => Guid.NewGuid());
        _db.DemoInvestments.AddRange(investments.Select(x => new DemoInvestment
        {
            Id = investmentMap[x.Id], DemoUserId = account.Id, PropertyId = x.PropertyId,
            Shares = x.Shares, InvestedAmount = x.InvestedAmount, CreatedAt = Shift(x.CreatedAt, state.SnapshotAt, now)
        }));
        var applicationMap = applications.ToDictionary(x => x.Id, _ => Guid.NewGuid());
        var transactionMap = userTransactions.ToDictionary(x => x.Id, _ => Guid.NewGuid());
        var offerMap = offers.ToDictionary(x => x.Id, _ => Guid.NewGuid());
        _db.DemoInvestmentApplications.AddRange(applications.Select(x => new DemoInvestmentApplication
        {
            Id = applicationMap[x.Id], DemoUserId = account.Id, PropertyId = x.PropertyId, RequestedAmount = x.RequestedAmount,
            RequestedShares = x.RequestedShares, ApprovedShares = x.ApprovedShares, ApprovedAmount = x.ApprovedAmount,
            Status = x.Status, IsPriority = x.IsPriority, StepNumber = x.StepNumber,
            CreatedAt = Shift(x.CreatedAt, state.SnapshotAt, now)
        }));
        _db.DemoRentalIncomes.AddRange(rentals.Select(x => new DemoRentalIncome
        {
            DemoInvestorId = account.Id, PropertyId = x.PropertyId, Amount = x.Amount,
            PayoutDate = Shift(x.PayoutDate, state.SnapshotAt, now),
            PayoutMonth = MonthStart(Shift(x.PayoutDate, state.SnapshotAt, now))
        }));
        _db.DemoUserTransactions.AddRange(userTransactions.Select(x => new DemoUserTransaction
        {
            Id = transactionMap[x.Id], DemoUserId = account.Id, Type = x.Type, Amount = x.Amount, Shares = x.Shares,
            PropertyId = x.PropertyId, PropertyTitle = x.PropertyTitle, Notes = RemapNotes(x.Notes, offerMap),
            Timestamp = Shift(x.Timestamp, state.SnapshotAt, now)
        }));
        _db.DemoKycDocuments.AddRange(documents.Select(x => new DemoKycDocument
        {
            DemoUserId = account.Id, Type = x.Type, Base64File = x.Base64File, Status = x.Status,
            UploadedAt = Shift(x.UploadedAt, state.SnapshotAt, now)
        }));
        _db.DemoMessages.AddRange(messages.Select(x => new DemoMessage
        {
            DemoRecipientId = account.Id, Title = x.Title, Content = x.Content, IsRead = x.IsRead,
            CreatedAt = Shift(x.CreatedAt, state.SnapshotAt, now)
        }));

        _db.DemoShareOffers.AddRange(offers.Select(x => new DemoShareOffer
        {
            Id = offerMap[x.Id], DemoSellerId = account.Id, PropertyId = x.PropertyId,
            DemoInvestmentId = x.DemoInvestmentId is Guid investmentId ? investmentMap[investmentId] : null,
            SharesForSale = x.SharesForSale, LockedInvestedAmount = x.LockedInvestedAmount,
            StartPricePerShare = x.StartPricePerShare, BuyoutPricePerShare = x.BuyoutPricePerShare,
            ExpirationDate = Shift(x.ExpirationDate, state.SnapshotAt, now), IsActive = x.IsActive,
            CreatedAt = Shift(x.CreatedAt, state.SnapshotAt, now)
        }));
        foreach (var log in state.ReservationLogs)
        {
            var details = JsonNode.Parse(log.Details)!.AsObject();
            var source = Guid.Parse(details["sourceId"]!.GetValue<string>());
            var debit = Guid.Parse(details["transactionId"]!.GetValue<string>());
            details["sourceId"] = applicationMap[source].ToString();
            details["transactionId"] = transactionMap[debit].ToString();
            details["affectedUser"] = account.Id.ToString();
            _db.DemoActionLogs.Add(new DemoActionLog { DemoUserId = account.Id, Action = log.Action,
                Details = details.ToJsonString(), Timestamp = Shift(log.Timestamp, state.SnapshotAt, now) });
        }

    }

    private async Task<TemplateState> LoadTemplateStateAsync(Guid templateId, CancellationToken cancellationToken)
    {
        var offers = await _db.DemoShareOffers.AsNoTracking().Where(x => x.DemoSellerId == templateId).ToListAsync(cancellationToken);
        var offerIds = offers.Select(x => x.Id).ToList();
        var snapshotAt = await _db.DemoActionLogs.AsNoTracking().Where(x => x.DemoUserId == templateId &&
            x.Action == "TemplateSeeded" && x.Details.StartsWith("W4-Fix3")).Select(x => (DateTime?)x.Timestamp)
            .SingleOrDefaultAsync(cancellationToken) ?? DateTime.UtcNow;
        return new TemplateState(snapshotAt,
            await _db.DemoInvestments.AsNoTracking().Where(x => x.DemoUserId == templateId).ToListAsync(cancellationToken),
            await _db.DemoInvestmentApplications.AsNoTracking().Where(x => x.DemoUserId == templateId).ToListAsync(cancellationToken),
            await _db.DemoRentalIncomes.AsNoTracking().Where(x => x.DemoInvestorId == templateId).ToListAsync(cancellationToken),
            await _db.DemoUserTransactions.AsNoTracking().Where(x => x.DemoUserId == templateId).ToListAsync(cancellationToken),
            await _db.DemoKycDocuments.AsNoTracking().Where(x => x.DemoUserId == templateId).ToListAsync(cancellationToken),
            await _db.DemoMessages.AsNoTracking().Where(x => x.DemoRecipientId == templateId).ToListAsync(cancellationToken),
            await _db.DemoMonthlyReports.AsNoTracking().Where(x => x.DemoUserId == templateId).ToListAsync(cancellationToken),
            offers,
            await _db.DemoActionLogs.AsNoTracking().Where(x => x.DemoUserId == templateId && x.Action == "ApplicateForInvestment").ToListAsync(cancellationToken),
            await _db.DemoShareOfferBids.AsNoTracking().Where(x => offerIds.Contains(x.DemoOfferId)).ToListAsync(cancellationToken),
            await _db.DemoShareTransactions.AsNoTracking()
                .Where(x => x.DemoBuyerId == templateId || x.DemoSellerId == templateId).ToListAsync(cancellationToken));
    }

    private async Task ValidateTemplateAsync(DemoUser template, TemplateState state, CancellationToken ct)
    {
        const string message = "Demo template requires owner reconciliation. Create the corrected template before cloning or resetting.";
        var versioned = await _db.DemoActionLogs.AsNoTracking().AnyAsync(x => x.DemoUserId == template.Id &&
            x.Action == "TemplateSeeded" && x.Details.StartsWith("W4-Fix3"), ct);
        var reserve = await InvestmentReserveTotals.ReadAsync(_db, template.Id, true, ct);
        var deltas = state.UserTransactions.Select(x => WalletTransactionDirection.Delta(x.Type, x.Amount)).ToList();
        if (!versioned || !reserve.Complete || deltas.Any(x => x == null) ||
            deltas.Sum(x => x ?? 0) != template.WalletBalance || state.Bids.Count != 0 || state.ShareTransactions.Count != 0 ||
            state.Offers.Any(x => x.DemoInvestmentId is not Guid id || !state.Investments.Any(i => i.Id == id && i.PropertyId == x.PropertyId)))
            throw new InvalidOperationException(message);

        // Cloning requires explicit source and debit IDs. Legacy ambiguous proofs are never copied.
        var applications = state.Applications.ToDictionary(x => x.Id);
        var transactions = state.UserTransactions.ToDictionary(x => x.Id);
        var proved = new HashSet<Guid>();
        var debits = new HashSet<Guid>();
        foreach (var log in state.ReservationLogs)
        {
            try
            {
                using var json = JsonDocument.Parse(log.Details);
                var j = json.RootElement;
                var source = j.GetProperty("sourceId").GetGuid();
                var debit = j.GetProperty("transactionId").GetGuid();
                if (j.GetProperty("affectedUser").GetGuid() != template.Id ||
                    !applications.TryGetValue(source, out var app) || !transactions.TryGetValue(debit, out var tx) ||
                    tx.Type != TransactionType.Investment || tx.PropertyId != app.PropertyId ||
                    tx.Amount != app.RequestedAmount || tx.Shares != app.RequestedShares ||
                    !proved.Add(source) || !debits.Add(debit)) throw new InvalidOperationException(message);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
            { throw new InvalidOperationException(message, ex); }
        }
        if (state.Applications.Any(x => (x.Status == "pending" || x.Status == "carried") && !proved.Contains(x.Id)))
            throw new InvalidOperationException(message);
        if (state.Offers.Any(x => !x.IsActive || x.SharesForSale <= 0 || x.LockedInvestedAmount < 0))
            throw new InvalidOperationException(message);
        var purchases = state.UserTransactions.Where(x => x.Type == TransactionType.Investment && !debits.Contains(x.Id)).ToList();
        var properties = purchases.Select(x => x.PropertyId).Concat(state.Investments.Select(x => (Guid?)x.PropertyId))
            .Concat(state.Offers.Select(x => (Guid?)x.PropertyId)).Distinct();
        foreach (var property in properties)
        {
            var bought = purchases.Where(x => x.PropertyId == property);
            var positions = state.Investments.Where(x => x.PropertyId == property);
            var listed = state.Offers.Where(x => x.PropertyId == property);
            if (bought.Any(x => x.Shares == null) ||
                bought.Sum(x => x.Shares ?? 0) != positions.Sum(x => x.Shares) + listed.Sum(x => x.SharesForSale) ||
                bought.Sum(x => x.Amount) != positions.Sum(x => x.InvestedAmount) + listed.Sum(x => x.LockedInvestedAmount))
                throw new InvalidOperationException(message);
        }
    }

    private static string? RemapNotes(string? notes, Dictionary<Guid, Guid> offers)
    {
        if (notes == null) return null;
        foreach (var (oldId, newId) in offers) notes = notes.Replace(oldId.ToString(), newId.ToString(), StringComparison.OrdinalIgnoreCase);
        return notes;
    }

    private sealed record TemplateState(
        DateTime SnapshotAt,
        List<DemoInvestment> Investments,
        List<DemoInvestmentApplication> Applications,
        List<DemoRentalIncome> Rentals,
        List<DemoUserTransaction> UserTransactions,
        List<DemoKycDocument> Documents,
        List<DemoMessage> Messages,
        List<DemoMonthlyReport> MonthlyReports,
        List<DemoShareOffer> Offers,
        List<DemoActionLog> ReservationLogs,
        List<DemoShareOfferBid> Bids,
        List<DemoShareTransaction> ShareTransactions);

    private async Task<string> UniqueClientNumber(CancellationToken cancellationToken)
    {
        string value;
        do value = $"DEMO-{ClientNumberGenerator.Generate()}";
        while (await _db.DemoUsers.AnyAsync(x => x.ClientNumber == value, cancellationToken));
        return value;
    }

    private static DateTime Shift(DateTime value, DateTime origin, DateTime target) => target + (value - origin);

    private static DateTime ShiftMonth(DateTime value, DateTime origin, DateTime target) =>
        MonthStart(target).AddMonths((value.Year - origin.Year) * 12 + value.Month - origin.Month);

    private static DateTime MonthStart(DateTime value) =>
        new(value.Year, value.Month, 1, 0, 0, 0, DateTimeKind.Utc);
}
