using System.Globalization;
using System.Data;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;
using RealEstateInvestment.Helpers;
using RealEstateInvestment.Models;
using RealEstateInvestment.Services.Forecast;
using System.Security.Claims;

namespace RealEstateInvestment.Services.Assistant;

internal sealed record InvestmentChoiceContext(Guid PropertyId, string Property, int Shares, decimal PricePerShare);

internal static class InvestmentChoices
{
    private static readonly Regex Compare = new(@"^\s*(?:compare|сравни(?:те)?)\b", RegexOptions.IgnoreCase);
    private static readonly Regex Recommend = new(@"^\s*(?:recommend|подбери(?:те)?|порекомендуй(?:те)?)\b", RegexOptions.IgnoreCase);
    private static readonly Regex AvailableOptions = new(@"(?:what can i (?:buy|afford|purchase)|what (?:can i|could i) (?:buy|purchase) with (?:my )?(?:available )?(?:balance|wallet)|options? (?:within|for) (?:my )?(?:wallet|balance)|что (?:я могу|можно) (?:купить|приобрести)|что доступно (?:на|при) (?:моём|моем|моём текущем)?\s*баланс\w*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PurchaseFollowUp = new(@"^\s*(?:(?:(?:and\s+)?if|а\s+если|если)\s+)?(?:i\s+)?(?:buy|purchase|acquire|куплю|приобрести|купить)\s+(?<shares>\d{1,9}|one|two|three|four|five|six|seven|eight|nine|ten|одну|один|два|две|три|четыре|пять|шесть|семь|восемь|девять|десять)\s+(?:shares?|дол\w*)(?:\s+(?:in|of|в)\s+(?<property>.+?))?[?.!]*\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ContextReference = new(@"\b(?:this|that|it|этот объект|эта недвижимость|этот|эта|это)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static async Task<AssistantAnswer?> ReadAsync(AppDbContext db, ClaimsPrincipal user, string input,
        AssistantLanguageSession.Conversation conversation, CancellationToken ct)
    {
        bool compare = Compare.IsMatch(input);
        var simulate = PurchaseFollowUp.Match(input);
        bool recommend = Recommend.IsMatch(input) || AvailableOptions.IsMatch(input);
        if (!compare && !recommend && !(conversation.InvestmentChoice is not null && simulate.Success)) return null;
        if (compare) return await ReadCoreAsync(db, user, input, conversation, ct);
        await using var snapshot = await db.Database.BeginTransactionAsync(
            db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite" ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead, ct);
        var answer = await ReadCoreAsync(db, user, input, conversation, ct);
        await snapshot.CommitAsync(ct);
        return answer;
    }

    private static async Task<AssistantAnswer?> ReadCoreAsync(AppDbContext db, ClaimsPrincipal user, string input,
        AssistantLanguageSession.Conversation conversation, CancellationToken ct)
    {
        bool compare = Compare.IsMatch(input);
        var simulate = PurchaseFollowUp.Match(input);
        bool recommend = Recommend.IsMatch(input) || AvailableOptions.IsMatch(input);
        if (!compare && !recommend && !(conversation.InvestmentChoice is not null && simulate.Success)) return null;
        if (!conversation.LanguageSelected) conversation.Russian = Regex.IsMatch(input, "[а-яё]", RegexOptions.IgnoreCase);
        string L(string en, string ru) => conversation.Russian ? ru : en;
        AssistantAnswer Reply(string value) => new("answered", AssistantKnowledge.Version,
            compare ? "investment-comparison" : "investment-recommendation", value, []);
        conversation.Turns.Clear();
        conversation.AccountTopic = null;
        var properties = await db.Properties.ExcludeTechnicalFixtures().AsNoTracking().Where(p => p.Status != "declined")
            .Select(p => new { p.Id, p.Title, p.Price, p.RealPrice, p.TotalShares, p.AvailableShares, p.Status, p.MonthlyRentalIncome }).ToListAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var global = await ForecastRateJournal.ReadAsync(db, null, ct);
        if (!compare && !recommend && simulate.Success && conversation.InvestmentChoice is { } previous)
        {
            var selected = properties.SingleOrDefault(p => p.Id == previous.PropertyId);
            if (simulate.Groups["property"].Success)
            {
                var requestedName = simulate.Groups["property"].Value.Trim();
                var selectedMatches = AssistantPropertyNames.Match(requestedName, properties, p => p.Title);
                if (selectedMatches.Length != 1)
                    return Reply(L("Name the property you want to model.", "Укажите объект, для которого нужно рассчитать сценарий."));
                selected = selectedMatches[0];
            }
            if (selected is null || selected.TotalShares <= 0 || selected.Price <= 0)
                return Reply(L("Current catalog data for that option is unavailable.", "Текущие данные каталога для этого варианта недоступны."));
            var shares = ParseShares(simulate.Groups["shares"].Value);
            var ownerId = user.GetUserId();
            var demoAccount = user.IsDemo();
            var wallet = demoAccount
                ? await db.DemoUsers.Where(x => x.Id == ownerId).Select(x => (decimal?)x.WalletBalance).SingleOrDefaultAsync(ct)
                : await db.Users.Where(x => x.Id == ownerId).Select(x => (decimal?)x.WalletBalance).SingleOrDefaultAsync(ct);
            if (wallet is null) return Reply(L("Wallet data is unavailable.", "Данные кошелька недоступны."));
            var catalogProperty = await db.Properties.AsNoTracking().Include(p => p.PaymentPlans).SingleAsync(p => p.Id == selected.Id, ct);
            var available = demoAccount ? await InvestmentStages.DemoAvailableSharesAsync(db, catalogProperty) : catalogProperty.AvailableShares;
            var canApply = InvestmentStages.CanApply(catalogProperty, InvestmentStages.Ordered(catalogProperty.PaymentPlans), available, DateTime.UtcNow);
            var perShare = selected.Price / selected.TotalShares;
            var cost = perShare * shares;
            var remaining = wallet.Value - cost;
            decimal? rent = selected.MonthlyRentalIncome > 0 && selected.TotalShares > 0
                ? selected.MonthlyRentalIncome * shares / selected.TotalShares : null;
            var portfolioPositions = await PositionValuesAsync(db, ownerId, demoAccount, ct);
            var investedTotal = portfolioPositions.Values.Sum();
            var heldValue = portfolioPositions.GetValueOrDefault(selected.Id);
            decimal? concentration = investedTotal > 0 ? heldValue / investedTotal * 100m : null;
            decimal? modeledConcentration = investedTotal + cost > 0 ? (heldValue + cost) / (investedTotal + cost) * 100m : null;
            var shareWord = conversation.Russian
                ? shares == 1 ? "долю" : shares is >= 2 and <= 4 ? "доли" : "долей"
                : shares == 1 ? "share" : "shares";
            conversation.InvestmentChoice = previous with { PropertyId = selected.Id, Property = selected.Title, Shares = shares, PricePerShare = perShare };
            return Reply(L($"Preliminary purchase model for {selected.Title}: {shares} {shareWord} at {Usd(perShare)} cost {Usd(cost)}; wallet remaining would be {Usd(remaining)}. Available shares: {available}. " +
                    (rent is null ? "Potential rent is unavailable because the property rental inputs are incomplete." : $"The configured monthly rental amount for these shares is {Usd(rent.Value)} before any investor-specific fee; that fee is unknown."),
                $"Предварительный сценарий покупки {selected.Title}: {shares} {shareWord} по {Usd(perShare)} стоят {Usd(cost)}; после условной покупки на балансе осталось бы {Usd(remaining)}. Доступно долей: {available}. " +
                    (rent is null ? "Потенциальная аренда недоступна: исходные данные объекта неполны." : $"Настроенная месячная сумма аренды для этих долей — {Usd(rent.Value)} до индивидуальной комиссии инвестора; комиссия неизвестна.")) +
                (remaining < 0 ? L(" The wallet balance would be insufficient.", " Средств на балансе не хватит.") : string.Empty) +
                (shares > available ? L(" The requested share count exceeds current availability.", " Запрошено больше долей, чем доступно сейчас.") : string.Empty) +
                (!canApply ? L(" Purchase is currently closed; this is hypothetical only.", " Покупка сейчас недоступна; сценарий гипотетический.") : string.Empty) +
                (concentration is null || modeledConcentration is null
                    ? L(" Portfolio concentration cannot be calculated from the available position data.", "Концентрацию портфеля невозможно рассчитать по доступным данным позиций.")
                    : L($" Recorded invested-cost concentration in this property would change from {Percent(concentration.Value)} to {Percent(modeledConcentration.Value)}.",
                        $"Доля этого объекта в сумме учтённых вложений изменилась бы с {Percent(concentration.Value)} до {Percent(modeledConcentration.Value)} после условной покупки.")) +
                L(" This is a simulation only; no purchase or financial operation was made.", " Это только моделирование; покупка и финансовая операция не выполнялись."));
        }
        if (compare)
        {
            var compareText = input;
            var contextPropertyId = conversation.Scenario?.PropertyId ?? conversation.InvestmentChoice?.PropertyId;
            var contextTitle = contextPropertyId is { } id ? properties.SingleOrDefault(p => p.Id == id)?.Title : null;
            if (contextTitle is not null && ContextReference.IsMatch(compareText))
                compareText = ContextReference.Replace(compareText, contextTitle);
            var matches = AssistantPropertyNames.Match(compareText, properties, p => p.Title);
            if (matches.Length != 2) return Reply(L("Name two distinct properties exactly as shown in the catalog.",
                "Укажите названия двух разных объектов как в каталоге."));
            var lines = new List<string>();
            foreach (var p in matches)
            {
                var rates = await ApprovedAsync(p.Id);
                var price = p.TotalShares > 0 && p.Price > 0 ? Usd(p.Price / p.TotalShares) : L("unknown", "неизвестна");
                var stress = rates is null ? L("approved stress rate unknown", "утверждённая стрессовая ставка отсутствует")
                    : L($"conditional stress {rates.Rates.Negative}% per year ({rates.Source}, {rates.AsOf:yyyy-MM-dd})",
                        $"условный стресс {rates.Rates.Negative}% в год ({rates.Source}, {rates.AsOf:yyyy-MM-dd})");
                var catalogProperty = await db.Properties.AsNoTracking().Include(x => x.PaymentPlans).SingleAsync(x => x.Id == p.Id, ct);
                var available = user.IsDemo() ? await InvestmentStages.DemoAvailableSharesAsync(db, catalogProperty) : catalogProperty.AvailableShares;
                var open = InvestmentStages.CanApply(catalogProperty, InvestmentStages.Ordered(catalogProperty.PaymentPlans), available, DateTime.UtcNow);
                var availability = open ? L($"available to purchase: {available}", $"доступно к покупке: {available}")
                    : L($"purchase closed, unallocated: {available}", $"покупка закрыта, свободно долей: {available}");
                var valuation = p.TotalShares > 0 && p.RealPrice > 0 ? Usd(p.RealPrice.Value / p.TotalShares) : L("unknown", "неизвестна");
                lines.Add(L($"{p.Title}: offer {price} per share, saved value {valuation} per share, {availability}, {stress}.",
                    $"{p.Title}: цена доли {price}, сохранённая оценка доли {valuation}, {availability}, {stress}."));
            }
            return Reply(string.Join("\n", lines) + "\n" + L("Prices can fall. Availability may change.", "Стоимость может снизиться. Наличие долей может измениться."))
                with { ComparisonPropertyIds = matches.Select(p => p.Id).ToArray() };
        }

        var criterion = Regex.Match(input, @"(?:budget|бюджет)\s+(\d{1,9})(?![\d.,])", RegexOptions.IgnoreCase);
        var owner = user.GetUserId();
        var demo = user.IsDemo();
        var balance = demo
            ? await db.DemoUsers.Where(x => x.Id == owner).Select(x => (decimal?)x.WalletBalance).SingleOrDefaultAsync(ct)
            : await db.Users.Where(x => x.Id == owner).Select(x => (decimal?)x.WalletBalance).SingleOrDefaultAsync(ct);
        if (balance is null) return Reply(L("Wallet data is unavailable.", "Данные кошелька недоступны."));
        var budget = criterion.Success ? decimal.Parse(criterion.Groups[1].Value, CultureInfo.InvariantCulture) : balance.Value;
        var holdings = demo
            ? await db.DemoInvestments.Where(x => x.DemoUserId == owner && x.Shares > 0).Select(x => x.PropertyId).ToListAsync(ct)
            : await db.Investments.Where(x => x.UserId == owner && x.Shares > 0).Select(x => x.PropertyId).ToListAsync(ct);
        var investedByProperty = await PositionValuesAsync(db, owner, demo, ct);
        if (demo)
        {
            var listings = await db.DemoShareOffers.AsNoTracking().Where(x => x.DemoSellerId == owner && x.IsActive && x.SharesForSale > 0)
                .Join(db.Properties, offer => offer.PropertyId, property => property.Id,
                    (offer, property) => offer.PropertyId).ToListAsync(ct);
            holdings.AddRange(listings);
        }
        else
        {
            var listings = await db.ShareOffers.AsNoTracking().Where(x => x.SellerId == owner && x.IsActive && x.ExpirationDate > DateTime.UtcNow && x.SharesForSale > 0)
                .Join(db.Properties, offer => offer.PropertyId, property => property.Id,
                    (offer, property) => offer.PropertyId).ToListAsync(ct);
            holdings.AddRange(listings);
        }
        var currentInvested = investedByProperty.Values.Sum();

        var limit = Math.Min(budget, balance.Value);
        // Match the workflow's open-stage requirement and use sandbox capacity for demo accounts.
        var now = DateTime.UtcNow;
        var catalogForAvailability = await db.Properties.ExcludeTechnicalFixtures().AsNoTracking()
            .Include(p => p.PaymentPlans).Where(p => p.Status != "declined" && p.TotalShares > 0 && p.Price > 0).ToListAsync(ct);
        var availableById = new Dictionary<Guid, int>();
        foreach (var p in catalogForAvailability)
        {
            var available = demo ? await InvestmentStages.DemoAvailableSharesAsync(db, p) : p.AvailableShares;
            if (InvestmentStages.CanApply(p, InvestmentStages.Ordered(p.PaymentPlans), available, now))
                availableById[p.Id] = available;
        }
        var candidates = properties.Where(p => availableById.GetValueOrDefault(p.Id) > 0 &&
                p.TotalShares > 0 && p.Price > 0)
            .Select(p => new { p.Id, p.Title, AvailableShares = availableById[p.Id], p.TotalShares, p.Price, p.MonthlyRentalIncome, Cost = p.Price / p.TotalShares })
            .Where(p => p.Cost <= limit).OrderBy(p => holdings.Contains(p.Id)).ThenBy(p => p.Cost).ThenBy(p => p.Id).Take(3).ToArray();
        var suggestions = new List<string>();
        conversation.InvestmentChoice = candidates.Length == 0 ? null : new(candidates[0].Id, candidates[0].Title, 1, candidates[0].Cost);
        foreach (var p in candidates)
        {
            var rates = await ApprovedAsync(p.Id);
            var affordable = Math.Min(p.AvailableShares, (int)Math.Min(int.MaxValue, decimal.Floor(limit / p.Cost)));
            var spend = p.Cost * affordable;
            var walletAfter = balance.Value - spend;
            decimal? monthlyRent = p.MonthlyRentalIncome is > 0 && p.TotalShares > 0
                ? p.MonthlyRentalIncome * affordable / p.TotalShares : null;
            var currentPropertyValue = investedByProperty.GetValueOrDefault(p.Id);
            var currentConcentration = currentInvested > 0 ? currentPropertyValue / currentInvested * 100m : (decimal?)null;
            var futureConcentration = currentInvested + spend > 0
                ? (currentPropertyValue + spend) / (currentInvested + spend) * 100m : (decimal?)null;
            var exposure = holdings.Contains(p.Id)
                ? L("Already held or listed in your portfolio. Another share adds exposure to this property.",
                    "Объект уже есть в портфеле или выставлен вами на продажу. Ещё одна доля увеличит вложение в этот объект.")
                : L("Adds a different property to your holdings.", "Добавляет другой объект в портфель.");
            var risk = rates is null
                ? L("No current approved rates.", "Актуальных утверждённых ставок нет.")
                : L($"Conditional stress {rates.Rates.Negative}% per year ({rates.Source}, {rates.AsOf:yyyy-MM-dd}).",
                    $"Условный стресс {rates.Rates.Negative}% в год ({rates.Source}, {rates.AsOf:yyyy-MM-dd}).");
            string? conditionalValues = null;
            if (rates is not null)
            {
                var property = await db.Properties.ExcludeTechnicalFixtures().AsNoTracking().Include(x => x.PaymentPlans)
                    .SingleOrDefaultAsync(x => x.Id == p.Id, ct);
                if (property is not null)
                {
                    var forecast = InvestmentForecast.Calculate(property, new ForecastRequest(affordable, rates.Rates, today, [1], null), today);
                    string Value(string scenario) => forecast.Scenarios.Single(x => x.Id == scenario).Points.Single(x => x.Year == 1).PositionValue is { } amount
                        ? Usd(amount) : L("unavailable", "недоступна");
                    conditionalValues = L($" Conditional one-year position values for {affordable} shares: stress {Value("negative")}, base {Value("base")}, optimistic {Value("optimistic")}; illustrative, not guaranteed.",
                        $" Условная стоимость позиции из {affordable} долей через год: стресс {Value("negative")}, базовый {Value("base")}, оптимистичный {Value("optimistic")}; это прогноз, не гарантия.");
                }
            }
            suggestions.Add(L($"{p.Title}: {p.AvailableShares} shares are available; each costs {Usd(p.Cost)}. At most {affordable} fit, leaving {Usd(walletAfter)} on your wallet if all {affordable} were bought.",
                $"{p.Title}: доступно {p.AvailableShares} долей по {Usd(p.Cost)}. В лимит помещается до {affordable}; после условной покупки всех {affordable} осталось бы {Usd(walletAfter)}.")
                + (monthlyRent is null
                    ? L(" Configured potential rent is unavailable.", " Потенциальная аренда не настроена.")
                    : L($" The configured monthly rental amount for that share count is {Usd(monthlyRent.Value)} before any investor-specific fee; the fee is unknown.",
                        $" Настроенная месячная сумма аренды для этого количества долей — {Usd(monthlyRent.Value)} до индивидуальной комиссии инвестора; комиссия неизвестна."))
                + (currentConcentration is null || futureConcentration is null
                    ? L(" Portfolio concentration cannot be calculated from the available position data.", "Концентрацию портфеля невозможно рассчитать по доступным данным позиций.")
                    : L($" Recorded invested-cost concentration in this property would change from {Percent(currentConcentration.Value)} to {Percent(futureConcentration.Value)} if all {affordable} shares were bought.",
                        $"Доля этого объекта в сумме учтённых вложений изменилась бы с {Percent(currentConcentration.Value)} до {Percent(futureConcentration.Value)} при условной покупке всех {affordable} долей."))
                + $" {exposure} {risk}{conditionalValues}");
        }
        return Reply(L($"Limit with your wallet balance: {Usd(limit)}. Options outside your holdings appear first, then by price within each group.",
            $"Лимит с учётом баланса: {Usd(limit)}. Сначала показаны объекты вне портфеля, затем варианты отсортированы по цене в каждой группе.")
            + (candidates.Length == 0 ? string.Empty : L($" An unqualified purchase follow-up will model the first option, {candidates[0].Title}.",
                $" Если в следующем уточнении не назвать объект, для расчёта будет выбран первый вариант: {candidates[0].Title}."))
            + "\n" + (suggestions.Count == 0 ? L("No eligible options in the screened catalog.", "Подходящих предложений среди проверенных нет.")
                : string.Join("\n", suggestions) + "\n" + L("These options can lose value. Price and availability may change.",
                    "Цена и наличие долей могут измениться. Стоимость вложения может снизиться.")));

        async Task<ForecastRateApproval?> ApprovedAsync(Guid id)
        {
            var local = await ForecastRateJournal.ReadAsync(db, id, ct);
            return ForecastRateJournal.IsCurrent(local, today) ? local : ForecastRateJournal.IsCurrent(global, today) ? global : null;
        }
    }

    private static string Usd(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture) + " USD";
    private static string Percent(decimal value) => value.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    internal static Task<Dictionary<Guid, decimal>> PositionValuesAsync(AppDbContext db, Guid owner, bool demo,
        CancellationToken ct) => demo
        ? db.DemoInvestments.AsNoTracking().Where(x => x.DemoUserId == owner && x.Shares > 0)
            .GroupBy(x => x.PropertyId).ToDictionaryAsync(g => g.Key, g => g.Sum(x => x.InvestedAmount), ct)
        : db.Investments.AsNoTracking().Where(x => x.UserId == owner && x.Shares > 0)
            .GroupBy(x => x.PropertyId).ToDictionaryAsync(g => g.Key, g => g.Sum(x => x.InvestedAmount), ct);

    private static int ParseShares(string value) => value.ToLowerInvariant() switch
    {
        "one" or "один" or "одну" => 1, "two" or "два" or "две" => 2, "three" or "три" => 3,
        "four" or "четыре" => 4, "five" or "пять" => 5, "six" or "шесть" => 6,
        "seven" or "семь" => 7, "eight" or "восемь" => 8, "nine" or "девять" => 9,
        "ten" or "десять" => 10, _ => int.Parse(value, CultureInfo.InvariantCulture)
    };
}
